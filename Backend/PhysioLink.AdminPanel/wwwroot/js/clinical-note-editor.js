// Clinical note editor (Views/ClinicalNote/Edit.cshtml).
//
// - Reads the form into { fieldKey: value } (empty fields left out; tables become
//   arrays of row objects) and autosaves it: every 15 s while there are unsaved
//   changes, when focus leaves a field, and when the tab is hidden or closed
//   (keepalive request).
// - Sends the version it last saw. A 409 stops autosave and offers a reload; a 400
//   puts the messages next to their fields; network errors retry with backoff.
// - Never rewrites what is in an input: saves only read the form.
//
// Note content is clinical data: never log it.
(function () {
    'use strict';

    var AUTOSAVE_MS = 15000;
    var MAX_RETRY_MS = 60000;
    var KEEPALIVE_MAX_BYTES = 60000; // browsers cap keepalive bodies at 64 KB
    var MAX_TABLE_ROWS = 50;

    function init() {
        var cfg = window.cnEditorConfig;
        var form = document.getElementById('cnEditorForm');
        if (!cfg || !form) return;

        var t = cfg.i18n;
        var token = form.querySelector('input[name="__RequestVerificationToken"]').value;
        var dateInput = document.getElementById('cnVisitDate');
        var statusEl = document.getElementById('cnSaveStatus');
        var statusText = statusEl.querySelector('.cn-save-text');
        var banner = document.getElementById('cnBanner');
        var errorBanner = document.getElementById('cnError');
        var fields = Array.prototype.slice.call(form.querySelectorAll('[data-cn-field]'));

        var version = cfg.version;
        var changeCount = 0;     // bumps on every edit
        var savedCount = 0;      // changeCount at the last successful save
        var inFlight = null;     // the save request in progress, if any
        var inFlightKeepalive = false;
        var stopped = false;     // conflict / note gone: no more saving from this page
        var sessionLost = false; // 401: wait for a manual save after unlocking again
        var blocked = false;     // 400: wait until the user changes something
        var retryDelay = 0;
        var retryTimer = null;
        var blurTimer = null;
        var leaving = false;     // signing or deleting: no "unsaved changes" prompt
        var lastRowMaps = {};    // table key -> the <tr>s behind each sent row index

        function isDirty() { return changeCount !== savedCount; }

        // ── status line ─────────────────────────────────────────────────
        function setStatus(state, text) {
            statusEl.setAttribute('data-state', state);
            statusText.textContent = text;
        }

        function markChanged() {
            changeCount++;
            blocked = false;
            if (!stopped && !sessionLost && !inFlight) setStatus('unsaved', t.unsaved);
        }

        // ── reading the form ────────────────────────────────────────────
        // Arabic-Indic digits and decimal separators become a JS number; anything
        // that still isn't a number is sent as typed so the API explains why.
        function toNumber(raw) {
            var s = raw.trim();
            if (!s) return undefined;
            var normal = s
                .replace(/[٠-٩]/g, function (d) { return String(d.charCodeAt(0) - 0x0660); })
                .replace(/[۰-۹]/g, function (d) { return String(d.charCodeAt(0) - 0x06F0); })
                .replace(/[٫,]/g, '.');
            return /^-?(\d+\.?\d*|\.\d+)$/.test(normal) ? Number(normal) : s;
        }

        function textValue(raw) { return raw.trim() ? raw : undefined; }

        function readTable(el) {
            var rows = [];
            var map = [];
            Array.prototype.forEach.call(el.querySelectorAll('[data-cn-row]'), function (tr) {
                var row = {};
                var any = false;
                Array.prototype.forEach.call(tr.querySelectorAll('[data-cn-col]'), function (cell) {
                    var value = cell.getAttribute('data-cn-coltype') === 'number' ? toNumber(cell.value) : textValue(cell.value);
                    if (value !== undefined) {
                        row[cell.getAttribute('data-cn-col')] = value;
                        any = true;
                    }
                });
                if (any) {
                    rows.push(row);
                    map.push(tr);
                }
            });
            return { value: rows.length ? rows : undefined, map: map };
        }

        function readField(el) {
            switch (el.getAttribute('data-cn-type')) {
                case 'text':
                case 'textarea':
                    return textValue(el.querySelector('input, textarea').value);
                case 'number':
                    return toNumber(el.querySelector('input').value);
                case 'scale':
                    var on = el.querySelector('[aria-checked="true"]');
                    return on ? parseInt(on.getAttribute('data-value'), 10) : undefined;
                case 'vas':
                    var vas = el.querySelector('.cn-vas');
                    return vas.getAttribute('data-empty') === 'true' ? undefined : parseInt(vas.querySelector('.cn-vas-line').value, 10);
                case 'select':
                case 'date':
                    return textValue(el.querySelector('select, input').value);
                case 'multiselect':
                case 'checklist':
                    var values = Array.prototype.map.call(el.querySelectorAll('input[type="checkbox"]:checked'), function (c) { return c.value; });
                    return values.length ? values : undefined;
                case 'body_map':
                    var regions = Array.prototype.map.call(el.querySelector('select').selectedOptions, function (o) { return o.value; });
                    return regions.length ? regions : undefined;
                case 'textgroup':
                    // { part: text } for the parts that have text.
                    var parts = {};
                    var anyPart = false;
                    Array.prototype.forEach.call(el.querySelectorAll('[data-cn-part]'), function (box) {
                        var text = textValue(box.value);
                        if (text !== undefined) { parts[box.getAttribute('data-cn-part')] = text; anyPart = true; }
                    });
                    return anyPart ? parts : undefined;
                case 'region_tests':
                    // { test: result } for every answered test, shown or not.
                    var tests = {};
                    var anyTest = false;
                    Array.prototype.forEach.call(el.querySelectorAll('.cn-test-btn[aria-checked="true"]'), function (btn) {
                        tests[btn.closest('[data-cn-test]').getAttribute('data-cn-test')] = btn.getAttribute('data-result');
                        anyTest = true;
                    });
                    return anyTest ? tests : undefined;
                default:
                    // home_exercises is filled in by the server and never sent.
                    return undefined;
            }
        }

        function serialize() {
            var content = {};
            var maps = {};
            fields.forEach(function (el) {
                var key = el.getAttribute('data-cn-field');
                var value;
                if (el.getAttribute('data-cn-type') === 'table') {
                    var table = readTable(el);
                    value = table.value;
                    maps[key] = table.map;
                } else {
                    value = readField(el);
                }
                if (value !== undefined) content[key] = value;
            });
            return { content: content, maps: maps };
        }

        // ── talking to the panel ────────────────────────────────────────
        function post(url, body, keepalive) {
            return fetch(url, {
                method: 'POST',
                credentials: 'same-origin',
                keepalive: !!keepalive,
                headers: {
                    'Content-Type': 'application/json',
                    'Accept': 'application/json',
                    'RequestVerificationToken': token
                },
                body: body
            }).then(function (res) {
                return res.json().catch(function () { return {}; }).then(function (data) {
                    // Someone switched profile in another tab. The owner can't write (403),
                    // and another therapist doesn't match this page's anti-forgery token (a
                    // 400 with nothing in it). Either way this note waits for its therapist.
                    var otherProfile = res.status === 403 || (res.status === 400 && !Object.keys(data).length);
                    return { status: otherProfile ? 401 : res.status, otherProfile: otherProfile, ok: res.ok, data: data };
                });
            });
        }

        function showBanner(text, opts) {
            opts = opts || {};
            banner.querySelector('.cn-banner-text').textContent = text;
            document.getElementById('cnReload').hidden = !opts.reload;
            document.getElementById('cnSignIn').hidden = !opts.signIn;
            banner.hidden = false;
            banner.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
        }

        function stop(message) {
            stopped = true;
            clearTimeout(retryTimer);
            setStatus('stopped', t.stopped);
            showBanner(message || t.generic, { reload: true });
        }

        function loseSession(res) {
            sessionLost = true;
            clearTimeout(retryTimer);
            setStatus('stopped', t.stopped);
            showBanner(res.otherProfile ? t.otherProfile : t.sessionExpired, { signIn: true });
        }

        function scheduleRetry() {
            retryDelay = retryDelay ? Math.min(retryDelay * 2, MAX_RETRY_MS) : 2000;
            setStatus('retrying', t.retrying);
            clearTimeout(retryTimer);
            retryTimer = setTimeout(function () { save(); }, retryDelay);
        }

        // Saves the form if it has unsaved changes (or always, when manual).
        // Resolves true when everything typed so far is saved.
        function save(manual) {
            if (stopped) return Promise.resolve(false);
            if (inFlight) return inFlight;
            if (sessionLost && !manual) return Promise.resolve(false);
            if (blocked && !manual) return Promise.resolve(false);
            if (!isDirty() && !manual) return Promise.resolve(true);

            clearTimeout(retryTimer);
            var snapshot = serialize();
            var sentCount = changeCount;
            var body = JSON.stringify({
                visitDate: dateInput.value,
                content: snapshot.content,
                version: version
            });
            var keepalive = new Blob([body]).size <= KEEPALIVE_MAX_BYTES;

            setStatus('saving', t.saving);
            inFlightKeepalive = keepalive;
            inFlight = post(cfg.urls.save, body, keepalive)
                .then(function (res) {
                    if (res.status === 401) { loseSession(res); return false; }

                    if (res.ok) {
                        version = res.data.version;
                        savedCount = sentCount;
                        retryDelay = 0;
                        blocked = false;
                        if (sessionLost) { sessionLost = false; banner.hidden = true; }
                        clearFieldErrors();
                        errorBanner.hidden = true;
                        setStatus(isDirty() ? 'unsaved' : 'saved',
                            isDirty() ? t.unsaved : t.saved.replace('{0}', res.data.savedAt));
                        return !isDirty();
                    }

                    if (res.status === 400) {
                        blocked = true;
                        lastRowMaps = snapshot.maps;
                        showErrors(res.data.errors || {}, res.data.message);
                        setStatus('invalid', t.invalid);
                        return false;
                    }

                    if (res.status === 409 || res.status === 404) {
                        stop(res.data.message);
                        return false;
                    }

                    scheduleRetry();
                    return false;
                })
                .catch(function () {
                    scheduleRetry();
                    return false;
                })
                .then(function (result) {
                    inFlight = null;
                    return result;
                });
            return inFlight;
        }

        // Waits for a save in progress, then saves whatever changed meanwhile.
        function saveNow() {
            return (inFlight || Promise.resolve()).then(function () { return save(true); });
        }

        // ── errors next to fields ───────────────────────────────────────
        function clearFieldErrors() {
            window.plForm.clearErrors(form);
            window.plForm.clearErrors(document.querySelector('.cn-editor-header'));
            markTabs();
        }

        function holderFor(baseKey) {
            return fields.filter(function (el) { return el.getAttribute('data-cn-error-key') === baseKey; })[0] || null;
        }

        // ── section tabs (one section shown at a time) ──────────────────
        var tabList = document.getElementById('cnTabs');
        var tabs = Array.prototype.slice.call(tabList.querySelectorAll('[data-cn-tab]'));
        var panels = Array.prototype.slice.call(form.querySelectorAll('[data-cn-section]'));

        // On a phone the tabs are one swipeable row: centre the chosen one in it.
        // (Moves only the row, never the page; works in RTL too.)
        function revealTab(key) {
            var tab = document.getElementById('cnt_' + key);
            if (!tab || tabList.scrollWidth <= tabList.clientWidth) return;
            var row = tabList.getBoundingClientRect();
            var box = tab.getBoundingClientRect();
            tabList.scrollLeft += (box.left + box.width / 2) - (row.left + row.width / 2);
        }

        function showSection(key, moveFocus) {
            var panel = panels.filter(function (p) { return p.getAttribute('data-cn-section') === key; })[0];
            if (!panel) return;
            tabs.forEach(function (tab) {
                var on = tab.getAttribute('data-cn-tab') === key;
                tab.classList.toggle('active', on);
                tab.setAttribute('aria-selected', on ? 'true' : 'false');
                tab.tabIndex = on ? 0 : -1;
                if (on && moveFocus) tab.focus();
            });
            panels.forEach(function (p) { p.hidden = p !== panel; });
            revealTab(key);
            // Textareas can't be sized while hidden.
            Array.prototype.forEach.call(panel.querySelectorAll('.cn-autogrow'), autoGrow);
            // Keep the place on reload (the section key only, never content).
            if (window.history.replaceState) window.history.replaceState(null, '', '#section-' + key);
            // Scrolled past the tabs (e.g. "Next" at the bottom): back to the top.
            if (tabList.getBoundingClientRect().top < 0) tabList.scrollIntoView({ block: 'start', behavior: 'smooth' });
        }

        function openSection(el) {
            var section = el.closest('[data-cn-section]');
            if (section && section.hidden) showSection(section.getAttribute('data-cn-section'));
        }

        // A dot on the tabs whose section has a field error.
        function markTabs() {
            tabs.forEach(function (tab) {
                var panel = document.getElementById(tab.getAttribute('aria-controls'));
                tab.querySelector('.cn-tab-dot').hidden = !(panel && panel.querySelector('[aria-invalid="true"]'));
            });
        }

        tabList.addEventListener('click', function (e) {
            var tab = e.target.closest('[data-cn-tab]');
            if (tab) showSection(tab.getAttribute('data-cn-tab'));
        });

        // Arrow keys move along the tabs (reversed in RTL), Home/End jump.
        tabList.addEventListener('keydown', function (e) {
            var i = tabs.indexOf(document.activeElement);
            if (i < 0) return;
            var rtl = getComputedStyle(tabList).direction === 'rtl';
            var step = { ArrowRight: rtl ? -1 : 1, ArrowLeft: rtl ? 1 : -1, ArrowDown: 1, ArrowUp: -1 }[e.key];
            var to = step ? (i + step + tabs.length) % tabs.length : e.key === 'Home' ? 0 : e.key === 'End' ? tabs.length - 1 : -1;
            if (to < 0) return;
            e.preventDefault();
            showSection(tabs[to].getAttribute('data-cn-tab'), true);
        });

        form.addEventListener('click', function (e) {
            var next = e.target.closest('[data-cn-next]');
            if (next) showSection(next.getAttribute('data-cn-next'), true);
        });

        // Puts each message under its field. Keys look like "section.field",
        // "section.field[2].column" (table cells) or "visitDate".
        // Returns the fields that got an error, in form order.
        function showErrors(errors, fallbackMessage) {
            clearFieldErrors();
            var perHolder = [];
            var unplaced = [];

            Object.keys(errors).forEach(function (key) {
                var message = (errors[key] || [])[0];
                if (!message) return;

                var lower = key.toLowerCase();
                if (lower === 'visitdate') { window.plForm.setFieldError(dateInput, message); return; }

                var match = /^(.+?)\[(\d+)\](?:\.(.+))?$/.exec(key);
                var holder = holderFor(match ? match[1] : key);
                // "section.field.part": a part of a textgroup, a test of region_tests.
                if (!holder && !match) holder = holderFor(key.replace(/\.[^.]+$/, ''));
                if (!holder) { unplaced.push(message); return; }

                var entry = perHolder.filter(function (e) { return e.holder === holder; })[0];
                if (!entry) { entry = { holder: holder, messages: [], target: null }; perHolder.push(entry); }

                if (match) {
                    var rows = lastRowMaps[holder.getAttribute('data-cn-field')] || [];
                    var tr = rows[parseInt(match[2], 10)];
                    var cell = tr && match[3] ? tr.querySelector('[data-cn-col="' + match[3] + '"]') : null;
                    if (cell) {
                        cell.setAttribute('aria-invalid', 'true');
                        entry.target = entry.target || cell;
                    }
                    message = t.row.replace('{0}', parseInt(match[2], 10) + 1) + ': ' + message;
                }
                entry.messages.push(message);
            });

            perHolder.forEach(function (e) {
                var target = e.target || e.holder.querySelector('input:not([type="hidden"]), textarea, select, button');
                window.plForm.setFieldError(target, e.messages.join(' · '));
            });
            markTabs();

            if (unplaced.length) {
                errorBanner.textContent = unplaced.join(' ');
                errorBanner.hidden = false;
            } else if (!perHolder.length && !Object.keys(errors).length && fallbackMessage) {
                errorBanner.textContent = fallbackMessage;
                errorBanner.hidden = false;
            }

            perHolder.sort(function (a, b) { return fields.indexOf(a.holder) - fields.indexOf(b.holder); });
            return perHolder.map(function (e) { return e.holder; });
        }

        function focusField(holder) {
            openSection(holder);
            holder.scrollIntoView({ block: 'center', behavior: 'smooth' });
            var target = holder.querySelector('[aria-invalid="true"]') ||
                holder.querySelector('input:not([type="hidden"]), textarea, select, button');
            if (target) setTimeout(function () { target.focus({ preventScroll: true }); }, 300);
        }

        // ── field behaviour ─────────────────────────────────────────────
        function autoGrow(textarea) {
            textarea.style.height = 'auto';
            textarea.style.height = (textarea.scrollHeight + 2) + 'px';
        }
        Array.prototype.forEach.call(form.querySelectorAll('.cn-autogrow'), autoGrow);

        // Back on the section the page was left on (after a reload).
        var startMatch = /^#section-(.+)$/.exec(window.location.hash);
        if (startMatch) {
            showSection(startMatch[1]);
            // Fonts and the page's own load scrolling can undo it: once more when loaded.
            window.addEventListener('load', function () { revealTab(startMatch[1]); });
        }
        // A #section-… link followed on this page switches section without a reload.
        window.addEventListener('hashchange', function () {
            var m = /^#section-(.+)$/.exec(window.location.hash);
            if (m) showSection(m[1]);
        });

        function updateAddButtons() {
            fields.forEach(function (el) {
                if (el.getAttribute('data-cn-type') !== 'table') return;
                var add = el.querySelector('[data-cn-add-row]');
                if (add) add.disabled = el.querySelectorAll('[data-cn-row]').length >= MAX_TABLE_ROWS;
            });
        }
        updateAddButtons();

        // Special tests: show the tests of the body regions that are ticked (and of any
        // region that already has an answer, so nothing recorded is hidden).
        function refreshRegionTests() {
            fields.forEach(function (el) {
                if (el.getAttribute('data-cn-type') !== 'region_tests') return;
                var source = fields.filter(function (f) {
                    return f.getAttribute('data-cn-field') === el.querySelector('[data-cn-group-by]').getAttribute('data-cn-group-by');
                })[0];
                var ticked = source
                    ? Array.prototype.map.call(source.querySelectorAll('input[type="checkbox"]:checked'), function (c) { return c.value; })
                    : [];
                var anyShown = false;
                Array.prototype.forEach.call(el.querySelectorAll('[data-cn-group]'), function (group) {
                    var show = ticked.indexOf(group.getAttribute('data-cn-group')) >= 0 ||
                        !!group.querySelector('.cn-test-btn[aria-checked="true"]');
                    group.hidden = !show;
                    anyShown = anyShown || show;
                });
                el.querySelector('[data-cn-regiontests-empty]').hidden = anyShown;
            });
        }
        refreshRegionTests();

        // Body map: the <select> under the illustration holds the value, and the shapes
        // follow it. One value can be several shapes (the same muscle in two views).
        function initBodyMap(map) {
            var select = map.querySelector('select');
            var tip = map.querySelector('[data-cn-bodymap-tip]');
            var shapes = Array.prototype.slice.call(map.querySelectorAll('[data-region]'));
            var list = null;

            function optionOf(region) {
                return Array.prototype.filter.call(select.options, function (o) { return o.value === region; })[0];
            }

            function paint() {
                var on = Array.prototype.map.call(select.selectedOptions, function (o) { return o.value; });
                shapes.forEach(function (s) { s.classList.toggle('is-on', on.indexOf(s.getAttribute('data-region')) >= 0); });
            }

            // The muscle under the mouse: named beside the pointer, lit in every view.
            function hover(region, e) {
                shapes.forEach(function (s) { s.classList.toggle('is-hover', !!region && s.getAttribute('data-region') === region); });
                tip.hidden = !region;
                if (!region) return;
                tip.textContent = names[region];
                // Above the pointer, and inside the window at the edges.
                var half = tip.offsetWidth / 2 + 8;
                tip.style.left = Math.min(Math.max(e.clientX, half), document.documentElement.clientWidth - half) + 'px';
                tip.style.top = (e.clientY - 12) + 'px';
            }

            // The list opens on the side with room for it: the header and the save bar stay
            // on screen and would cover it.
            function placeList(dropdown) {
                var box = list.control.getBoundingClientRect();
                var below = document.querySelector('.cn-editor-footer').getBoundingClientRect().top - box.bottom;
                var above = box.top - document.querySelector('.cn-editor-header').getBoundingClientRect().bottom;
                var gap = 16;
                var up = below < 224 + gap && above > below;
                dropdown.classList.toggle('cn-list-up', up);
                dropdown.querySelector('.ts-dropdown-content').style.maxHeight =
                    Math.max(96, Math.min(224, (up ? above : below) - gap)) + 'px';
            }

            // Read before Tom Select, which moves the options around.
            var names = {};
            Array.prototype.forEach.call(select.options, function (o) { names[o.value] = o.text; });

            if (window.TomSelect) {
                list = new window.TomSelect(select, {
                    plugins: { remove_button: { title: t.remove } },
                    maxOptions: null,
                    hideSelected: true,
                    closeAfterSelect: true,
                    onDropdownOpen: placeList
                });
                // Typing in the search box is not a change to the note.
                list.control_input.addEventListener('input', function (e) { e.stopPropagation(); });
            }

            // Fired by the list itself, by Tom Select and by the taps below.
            select.addEventListener('input', paint);

            map.addEventListener('click', function (e) {
                var shape = e.target.closest('[data-region]');
                if (!shape) return;
                var region = shape.getAttribute('data-region');
                var option = optionOf(region);
                var isOn = !!option && option.selected;
                if (list) {
                    if (isOn) list.removeItem(region); else list.addItem(region);
                } else {
                    option.selected = !isOn;
                    select.dispatchEvent(new Event('input', { bubbles: true }));
                }
            });

            map.addEventListener('pointermove', function (e) {
                if (e.pointerType === 'touch') return;
                var shape = e.target.closest('[data-region]');
                hover(shape ? shape.getAttribute('data-region') : null, e);
            });
            map.addEventListener('pointerleave', function () { hover(null); });

            paint();
        }
        Array.prototype.forEach.call(form.querySelectorAll('[data-cn-bodymap]'), initBodyMap);

        // VAS: the line has no mark until it is touched, and the mark can be cleared.
        function setVas(vas, marked) {
            var line = vas.querySelector('.cn-vas-line');
            if (!marked) line.value = 0;
            var decimals = line.step === '1' ? 1 : 0; // a whole-number scale moves in tens
            var text = marked ? (parseInt(line.value, 10) / 10).toFixed(decimals) + ' / 10' : vas.getAttribute('data-empty-text');
            vas.setAttribute('data-empty', marked ? 'false' : 'true');
            vas.querySelector('.cn-vas-value').textContent = text;
            line.setAttribute('aria-valuetext', text);
            vas.querySelector('.cn-vas-clear').hidden = !marked;
        }

        form.addEventListener('input', function (e) {
            if (e.target.classList.contains('cn-autogrow')) autoGrow(e.target);
            if (e.target.classList.contains('cn-vas-line')) setVas(e.target.closest('.cn-vas'), true);
            if (e.target.type === 'checkbox') refreshRegionTests();
            markChanged();
        });

        // An unmarked line sits at 0, so choosing exactly "no pain" moves nothing and
        // fires no "input": take the key press (or the click, below) as the mark.
        form.addEventListener('keydown', function (e) {
            if (!e.target.classList.contains('cn-vas-line')) return;
            if (['Home', 'ArrowLeft', 'ArrowDown', 'PageDown'].indexOf(e.key) < 0) return;
            var vas = e.target.closest('.cn-vas');
            if (vas.getAttribute('data-empty') === 'true') { setVas(vas, true); markChanged(); }
        });
        // Checkboxes, selects and dates fire "input" too, so no "change" listener on
        // the form (a late "change" after a save would mark it dirty again).
        dateInput.addEventListener('change', markChanged);

        form.addEventListener('click', function (e) {
            // Scale: tap a value to choose it, tap it again to clear.
            var scaleBtn = e.target.closest('.cn-scale-btn');
            if (scaleBtn) {
                var wasOn = scaleBtn.getAttribute('aria-checked') === 'true';
                Array.prototype.forEach.call(scaleBtn.parentNode.querySelectorAll('.cn-scale-btn'), function (b) {
                    b.setAttribute('aria-checked', 'false');
                });
                if (!wasOn) scaleBtn.setAttribute('aria-checked', 'true');
                markChanged();
                return;
            }

            // Special test: tap an answer to choose it, tap it again to clear.
            var testBtn = e.target.closest('.cn-test-btn');
            if (testBtn) {
                var wasChosen = testBtn.getAttribute('aria-checked') === 'true';
                Array.prototype.forEach.call(testBtn.parentNode.querySelectorAll('.cn-test-btn'), function (b) {
                    b.setAttribute('aria-checked', 'false');
                });
                if (!wasChosen) testBtn.setAttribute('aria-checked', 'true');
                markChanged();
                return;
            }

            var vas = e.target.closest('.cn-vas');
            if (vas) {
                if (e.target.closest('.cn-vas-clear')) {
                    setVas(vas, false);
                    vas.querySelector('.cn-vas-line').focus();
                    markChanged();
                } else if (e.target.classList.contains('cn-vas-line') && vas.getAttribute('data-empty') === 'true') {
                    setVas(vas, true);
                    markChanged();
                }
                return;
            }

            var holder = e.target.closest('[data-cn-field]');
            if (!holder) return;

            if (e.target.closest('[data-cn-add-row]')) {
                var tbody = holder.querySelector('[data-cn-rows]');
                var template = holder.querySelector('[data-cn-row-template]');
                tbody.appendChild(template.content.cloneNode(true));
                var added = tbody.lastElementChild;
                var first = added && added.querySelector('input, select');
                if (first) first.focus();
                updateAddButtons();
                return;
            }

            var remove = e.target.closest('[data-cn-remove-row]');
            if (remove) {
                var tr = remove.closest('[data-cn-row]');
                var hadValue = Array.prototype.some.call(tr.querySelectorAll('[data-cn-col]'), function (c) { return c.value.trim() !== ''; });
                var rowsBody = tr.parentNode;
                rowsBody.removeChild(tr);
                // Keep one empty row to type into.
                if (!rowsBody.querySelector('[data-cn-row]')) {
                    rowsBody.appendChild(holder.querySelector('[data-cn-row-template]').content.cloneNode(true));
                }
                updateAddButtons();
                if (hadValue) markChanged();
            }
        });

        // Save when focus leaves a field (after a moment, so moving between chips
        // or table cells of one field doesn't send a save each time).
        form.addEventListener('focusout', function (e) {
            var left = e.target.closest('[data-cn-field]');
            clearTimeout(blurTimer);
            blurTimer = setTimeout(function () {
                var now = document.activeElement && document.activeElement.closest && document.activeElement.closest('[data-cn-field]');
                if (now !== left && isDirty()) save();
            }, 400);
        });

        setInterval(function () {
            if (isDirty() && !inFlight) save();
        }, AUTOSAVE_MS);

        document.addEventListener('visibilitychange', function () {
            if (document.visibilityState === 'hidden' && isDirty()) save();
        });

        window.addEventListener('pagehide', function () {
            if (isDirty() && !inFlight && !leaving) save();
        });

        // The idle lock (idle.js) asks before it closes the profile: is anything unsaved,
        // and save it now.
        window.plIdleHook = {
            dirty: function () { return isDirty() || !!inFlight; },
            flush: function () { return isDirty() || inFlight ? saveNow() : Promise.resolve(true); }
        };

        // Closing the tab: send what's left with a keepalive request. Only ask the
        // browser to warn when that can't be relied on.
        window.addEventListener('beforeunload', function (e) {
            if (leaving || window.plIdleLocking || !isDirty()) return;
            if (!inFlight && !stopped && !sessionLost) save();
            if (stopped || sessionLost || !inFlightKeepalive) {
                e.preventDefault();
                e.returnValue = '';
            }
        });

        document.addEventListener('keydown', function (e) {
            if ((e.ctrlKey || e.metaKey) && (e.key === 's' || e.key === 'S')) {
                e.preventDefault();
                saveNow();
            }
        });

        document.getElementById('cnReload').addEventListener('click', function () {
            leaving = true;
            window.location.reload();
        });

        // Print what's on screen: open the tab now (so it isn't blocked as a popup),
        // and point it at the report once the latest changes are saved.
        document.getElementById('cnPrint').addEventListener('click', function (e) {
            if (!isDirty() && !inFlight) return;
            e.preventDefault();
            var url = this.href;
            var win = window.open('', '_blank');
            saveNow().then(function (saved) {
                // Not saved (e.g. a field error): stay here, where the error shows,
                // rather than print an older version.
                if (!saved) {
                    if (win) win.close();
                    return;
                }
                if (win) win.location.href = url;
                else window.location.href = url; // pop-ups blocked: show it here
            });
        });

        document.getElementById('cnSaveNow').addEventListener('click', function () {
            var button = this;
            var stopLoading = window.plLoading.start(button);
            saveNow().then(function (saved) {
                stopLoading();
                if (saved) window.plConfirm.pulse(button);
            }, stopLoading);
        });

        // The side panel starts closed below the form on narrow screens.
        if (window.matchMedia('(max-width: 1100px)').matches) {
            Array.prototype.forEach.call(document.querySelectorAll('[data-cn-side]'), function (d) { d.open = false; });
        }

        // ── dialogs ─────────────────────────────────────────────────────
        function openModal(modal) {
            window.plForm.clearErrors(modal);
            modal.classList.add('modal-visible');
            window.plModal.opened(modal);
        }

        function closeModal(modal) {
            modal.classList.remove('modal-visible');
            window.plModal.closed(modal);
        }

        Array.prototype.forEach.call(document.querySelectorAll('#cnSignModal, #cnDeleteModal'), function (modal) {
            Array.prototype.forEach.call(modal.querySelectorAll('[data-cn-close]'), function (b) {
                b.addEventListener('click', function () { closeModal(modal); });
            });
        });

        document.addEventListener('keydown', function (e) {
            if (e.key !== 'Escape') return;
            Array.prototype.forEach.call(document.querySelectorAll('#cnSignModal.modal-visible, #cnDeleteModal.modal-visible'), closeModal);
        });

        // ── sign ────────────────────────────────────────────────────────
        var signModal = document.getElementById('cnSignModal');
        var attest = document.getElementById('cnAttest');
        var missing = document.getElementById('cnMissing');
        var missingList = document.getElementById('cnMissingList');
        var signSubmit = document.getElementById('cnSignSubmit');

        document.getElementById('cnSignOpen').addEventListener('click', function () {
            missing.hidden = true;
            attest.checked = false;
            openModal(signModal);
        });

        function listMissing(holders) {
            missingList.innerHTML = '';
            holders.forEach(function (holder) {
                var section = holder.closest('[data-cn-section]');
                var li = document.createElement('li');
                var button = document.createElement('button');
                button.type = 'button';
                button.className = 'cn-missing-link';
                button.textContent = (section ? section.getAttribute('data-cn-section-title') + ' › ' : '') + holder.getAttribute('data-cn-label');
                button.addEventListener('click', function () {
                    closeModal(signModal);
                    focusField(holder);
                });
                li.appendChild(button);
                missingList.appendChild(li);
            });
            missing.hidden = holders.length === 0;
        }

        signSubmit.addEventListener('click', function () {
            window.plForm.clearErrors(signModal);
            missing.hidden = true;
            if (!attest.checked) {
                window.plForm.setFieldError(attest, t.attest);
                return;
            }

            var stopLoading = window.plLoading.start(signSubmit);

            // Sign exactly what's on screen: save first if anything changed.
            var ready = isDirty() || inFlight ? saveNow() : Promise.resolve(true);
            ready.then(function (saved) {
                if (!saved || isDirty()) {
                    stopLoading();
                    if (stopped || sessionLost) { closeModal(signModal); return; }
                    window.plForm.showFormError(signModal, t.fixFirst);
                    return;
                }

                leaving = true;
                return post(cfg.urls.sign, JSON.stringify({ version: version }), false)
                    .then(function (res) {
                        if (res.ok && res.data.redirectUrl) {
                            return window.plConfirm.pulse(signSubmit).then(function () {
                                window.location.href = res.data.redirectUrl;
                            });
                        }
                        leaving = false;
                        stopLoading();

                        if (res.status === 401) { closeModal(signModal); loseSession(res); return; }
                        if (res.status === 409 || res.status === 404) { closeModal(signModal); stop(res.data.message); return; }
                        if (res.status === 400) {
                            var holders = showErrors(res.data.errors || {});
                            listMissing(holders);
                            if (!holders.length) window.plForm.showFormError(signModal, res.data.message || t.generic);
                            return;
                        }
                        window.plForm.showFormError(signModal, res.data.message || t.generic);
                    });
            }).catch(function () {
                leaving = false;
                stopLoading();
                window.plForm.showFormError(signModal, t.network);
            });
        });

        // ── delete ──────────────────────────────────────────────────────
        var deleteModal = document.getElementById('cnDeleteModal');
        var deleteSubmit = document.getElementById('cnDeleteSubmit');

        document.getElementById('cnDeleteOpen').addEventListener('click', function () { openModal(deleteModal); });

        deleteSubmit.addEventListener('click', function () {
            var stopLoading = window.plLoading.start(deleteSubmit);
            leaving = true;
            stopped = true; // no autosave racing the delete
            clearTimeout(retryTimer);

            (inFlight || Promise.resolve())
                .then(function () { return post(cfg.urls.remove, JSON.stringify({ version: version }), false); })
                .then(function (res) {
                    if (res.ok && res.data.redirectUrl) {
                        window.location.href = res.data.redirectUrl;
                        return;
                    }
                    leaving = false;
                    stopped = false;
                    stopLoading();
                    if (res.status === 401) { closeModal(deleteModal); loseSession(res); return; }
                    // Changed (or signed, or deleted) elsewhere since this page last saved.
                    if (res.status === 409 || res.status === 404) { closeModal(deleteModal); stop(res.data.message); return; }
                    window.plForm.showFormError(deleteModal, res.data.message || t.generic);
                })
                .catch(function () {
                    leaving = false;
                    stopped = false;
                    stopLoading();
                    window.plForm.showFormError(deleteModal, t.network);
                });
        });
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();
