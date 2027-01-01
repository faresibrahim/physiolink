// Shared admin-panel behaviour: dialog focus handling, inline form errors and
// toast dismissal. Every page-level script builds on these rather than
// re-implementing them per modal.
(function () {
    'use strict';

    var FOCUSABLE = [
        'a[href]', 'button:not([disabled])', 'input:not([disabled])',
        'select:not([disabled])', 'textarea:not([disabled])', '[tabindex]:not([tabindex="-1"])'
    ].join(',');

    function visibleFocusable(root) {
        return Array.prototype.filter.call(
            root.querySelectorAll(FOCUSABLE),
            function (el) { return el.offsetParent !== null || el === document.activeElement; }
        );
    }

    // The element that opened the dialog, so focus can go back where it started.
    var returnFocusTo = null;

    // Keeps Tab inside the open dialog — without it, tabbing walks the page
    // behind the scrim and the keyboard user loses the dialog entirely.
    function trapTab(e) {
        if (e.key !== 'Tab') return;
        var overlay = document.querySelector('.modal-overlay.modal-visible');
        if (!overlay) return;

        var items = visibleFocusable(overlay);
        if (!items.length) return;

        var first = items[0];
        var last = items[items.length - 1];

        // The PIN pad puts the focus on the dialog itself, which comes before its first button.
        if (e.shiftKey && (document.activeElement === first || items.indexOf(document.activeElement) === -1)) {
            e.preventDefault();
            last.focus();
        } else if (!e.shiftKey && document.activeElement === last) {
            e.preventDefault();
            first.focus();
        }
    }

    document.addEventListener('keydown', trapTab);

    // Called by every open*Modal() helper once the overlay is visible.
    function onModalOpen(overlay) {
        if (!overlay) return;
        returnFocusTo = document.activeElement;
        document.body.style.overflow = 'hidden';

        var items = visibleFocusable(overlay);
        var target = overlay.querySelector('input:not([type=hidden]):not([disabled]), textarea, select') || items[0];
        if (target) {
            // Let the browser paint the dialog before moving the caret into it.
            window.requestAnimationFrame(function () { target.focus(); });
        }
    }

    function onModalClose(overlay) {
        document.body.style.overflow = '';
        clearErrors(overlay);
        if (returnFocusTo && document.contains(returnFocusTo)) {
            returnFocusTo.focus();
        }
        returnFocusTo = null;
    }

    var WARNING_ICON =
        '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" ' +
        'stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' +
        '<circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/>' +
        '<line x1="12" y1="16" x2="12.01" y2="16"/></svg>';

    // Marks one field invalid and writes the reason under it, replacing the
    // browser alert() dialogs these forms used to throw.
    function setFieldError(field, message) {
        if (!field) return;
        field.setAttribute('aria-invalid', 'true');

        var group = field.closest('.form-group, .field');
        if (!group) return;

        var slot = group.querySelector('.field-error');
        if (!slot) {
            slot = document.createElement('span');
            slot.className = 'field-error';
            group.appendChild(slot);
        }
        slot.innerHTML = WARNING_ICON + '<span></span>';
        slot.lastChild.textContent = message;
        slot.hidden = false;
    }

    function clearErrors(scope) {
        if (!scope) return;
        Array.prototype.forEach.call(scope.querySelectorAll('[aria-invalid="true"]'), function (el) {
            el.removeAttribute('aria-invalid');
        });
        Array.prototype.forEach.call(scope.querySelectorAll('.field-error'), function (el) {
            el.hidden = true;
        });
        var banner = scope.querySelector('.form-error-banner');
        if (banner) banner.hidden = true;
    }

    // Shows a form-level message (a failed fetch, a rejected save) in the
    // dialog itself instead of an OS alert box.
    function showFormError(scope, message) {
        if (!scope) return;
        var banner = scope.querySelector('.form-error-banner');
        if (!banner) return;
        banner.textContent = message;
        banner.hidden = false;
    }

    // "{0} is required." in the page's language (window.plI18n, set by _Layout).
    function requiredMessage(label) {
        var template = (window.plI18n && window.plI18n.required) || '{0} is required.';
        return template.replace('{0}', label);
    }

    // Validates a set of [field, label] pairs; returns true when all are filled.
    // Focuses the first offender so the keyboard lands where the fix is.
    function requireFields(scope, pairs) {
        clearErrors(scope);
        var firstBad = null;

        pairs.forEach(function (pair) {
            var field = typeof pair[0] === 'string' ? document.getElementById(pair[0]) : pair[0];
            if (!field) return;
            if (!field.value.trim()) {
                setFieldError(field, requiredMessage(pair[1]));
                if (!firstBad) firstBad = field;
            }
        });

        // Optional fields the browser finds wrong (a date of birth in the future).
        Array.prototype.forEach.call(scope.querySelectorAll('[data-invalid-message]'), function (field) {
            if (!field.validity.valid) {
                setFieldError(field, field.getAttribute('data-invalid-message'));
                if (!firstBad) firstBad = field;
            }
        });

        if (firstBad) firstBad.focus();
        return !firstBad;
    }

    // A message floating over the page (.page-toasts) fades; one that is part of it just goes.
    function dismissAlert(el) {
        if (!el.closest('.page-toasts')) { el.hidden = true; return; }
        el.classList.add('is-leaving');
        window.setTimeout(function () { el.hidden = true; }, FADE_MS);
    }

    // Page toasts: success fades on its own, errors wait to be dismissed.
    function initToasts() {
        var success = document.getElementById('pl-toast-success');
        confirmPost(success);
        if (success) {
            window.setTimeout(function () { dismissAlert(success); }, 4000);
        }

        Array.prototype.forEach.call(document.querySelectorAll('.alert-dismiss'), function (btn) {
            btn.addEventListener('click', function () {
                var alertEl = btn.closest('.alert');
                if (alertEl) dismissAlert(alertEl);
            });
        });

        // A toast restored from the back/forward cache is stale by definition.
        window.addEventListener('pageshow', function (e) {
            if (!e.persisted) return;
            Array.prototype.forEach.call(document.querySelectorAll('.alert'), function (el) {
                el.hidden = true;
            });
        });
    }

    // Table row "⋮" menus ([data-dt-menu]). The list is position: fixed and
    // placed under its button so the table's scroll container can't clip it.
    // One open at a time; outside click, Escape, Tab, scroll or resize close it.
    function initRowMenus() {
        var open = null;

        function close(returnFocus) {
            if (!open) return;
            open.list.hidden = true;
            open.toggle.setAttribute('aria-expanded', 'false');
            if (returnFocus) open.toggle.focus();
            open = null;
        }

        function place(toggle, list) {
            var r = toggle.getBoundingClientRect();
            var rtl = document.documentElement.dir === 'rtl';
            var width = list.offsetWidth;
            var height = list.offsetHeight;
            var left = rtl ? r.left : r.right - width;
            left = Math.max(8, Math.min(left, window.innerWidth - width - 8));
            var top = r.bottom + 4;
            if (top + height > window.innerHeight - 8) top = Math.max(8, r.top - height - 4);
            list.style.left = left + 'px';
            list.style.top = top + 'px';
        }

        // Capture phase: runs before an item's own onclick, so the menu closes and
        // focus is back on its button before a dialog opens (and later returns there).
        document.addEventListener('click', function (e) {
            var toggle = e.target.closest('[data-dt-menu-toggle]');
            if (toggle) {
                var list = toggle.closest('[data-dt-menu]').querySelector('.dt-menu-list');
                var wasOpen = open && open.toggle === toggle;
                close(false);
                if (wasOpen) return;
                list.hidden = false;
                toggle.setAttribute('aria-expanded', 'true');
                open = { toggle: toggle, list: list };
                place(toggle, list);
                // Keyboard activation (detail 0) moves focus into the menu
                if (e.detail === 0) {
                    var first = list.querySelector('[role="menuitem"]');
                    if (first) first.focus();
                }
                return;
            }
            if (!open) return;
            if (e.target.closest('[role="menuitem"]') && open.list.contains(e.target)) close(true);
            else if (!open.list.contains(e.target)) close(false);
        }, true);

        document.addEventListener('keydown', function (e) {
            if (!open) return;
            if (e.key === 'Escape') {
                close(true);
            } else if (e.key === 'Tab') {
                close(false);
            } else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
                e.preventDefault();
                var items = Array.prototype.slice.call(open.list.querySelectorAll('[role="menuitem"]'));
                var i = items.indexOf(document.activeElement);
                i = e.key === 'ArrowDown' ? (i + 1) % items.length : (i - 1 + items.length) % items.length;
                items[i].focus();
            }
        });

        window.addEventListener('resize', function () { close(false); });
        window.addEventListener('scroll', function () { close(false); }, true);
        return close;
    }

    // ---- Pulse to confirm ------------------------------------------------------
    // Once the server has said yes, the button that was pressed turns green with a tick,
    // beats once and goes back (PULSE TO CONFIRM in physiolink.css). Never on the click
    // itself, and never for Delete, Reject or Cancel.
    var PULSE_SEEN_MS = 650;
    var PULSE_HOLD_MS = 1400;
    var FADE_MS = 200; // the icon crossfades in physiolink.css
    var PULSE_KEY = 'pl-pulse';
    var PULSES = '.btn-primary, .btn-success, .st-btn-primary, .dt-btn-primary, [data-pulse]';

    // Resolves when the beat has been seen, for a caller that then closes or leaves.
    function pulse(el) {
        window.clearTimeout(el.plPulseTimer);
        el.classList.remove('is-confirmed', 'is-settling');
        void el.offsetWidth; // so a second save in a row beats again
        el.classList.add('is-confirmed');
        el.plPulseTimer = window.setTimeout(function () {
            el.classList.remove('is-confirmed');
            if (!el.matches('button')) return;
            el.classList.add('is-settling');
            el.plPulseTimer = window.setTimeout(function () { el.classList.remove('is-settling'); }, FADE_MS);
        }, PULSE_HOLD_MS);
        return new Promise(function (resolve) { window.setTimeout(resolve, PULSE_SEEN_MS); });
    }

    // Most saves post a form and come back on a new page, so the form is remembered across
    // the reload: its action and the ids it posts (two rows can share an action).
    function formKey(form) {
        var ids = Array.prototype.filter.call(form.elements, function (el) {
            return el.type === 'hidden' && /id$/i.test(el.name);
        }).map(function (el) { return el.value; });
        return [form.getAttribute('action') || location.pathname].concat(ids).join('|');
    }

    function rememberPost(form, button) {
        if (!button.matches(PULSES)) return;
        try { window.sessionStorage.setItem(PULSE_KEY, formKey(form)); } catch (e) { /* storage blocked */ }
    }

    function inView(el) {
        var r = el.getClientRects()[0];
        return !!r && r.top >= 0 && r.bottom <= window.innerHeight;
    }

    // The page after the post. No success message means it failed: nothing pulses. When the
    // button is gone (its dialog closed) or scrolled away, the message pulses instead.
    function confirmPost(message) {
        var key = null;
        try {
            key = window.sessionStorage.getItem(PULSE_KEY);
            window.sessionStorage.removeItem(PULSE_KEY);
        } catch (e) { /* storage blocked */ }
        if (!key || !message) return;

        var button = null;
        Array.prototype.forEach.call(document.forms, function (form) {
            if (button || formKey(form) !== key) return;
            button = Array.prototype.filter.call(form.elements, function (el) {
                return el.type === 'submit' && el.matches(PULSES) && inView(el);
            })[0] || null;
        });
        // A moment for the eye to land on the new page.
        window.setTimeout(function () { pulse(button || message); }, 200);
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initToasts);
    } else {
        initToasts();
    }
    var closeRowMenu = initRowMenus();
    initRubberBand();
    initPageProgress();
    initMenuPreload();

    // ---- Rubber band -----------------------------------------------------------
    // A list (or the page) wheeled past its end gives a little, less the further it is
    // pulled, then springs back. Works on anything that scrolls, with nothing to add to it.
    // Mouse wheel only: touchscreens and touchpads are left to the browser, which has its
    // own bounce on most devices, and two at once would fight.
    function initRubberBand() {
        var GIVE = 0.35;      // how easily it stretches
        var LIMIT = 120;      // px it can approach and never reach (less in a short list)
        var HOLD_MS = 90;     // after the last notch, before it lets go
        var LATCH_MS = 500;   // browsers keep one wheel gesture on the box it began in

        var calm = window.matchMedia('(prefers-reduced-motion: reduce)');
        var root = document.scrollingElement || document.documentElement;
        var page = document.querySelector('.main > .screens');
        var bands = new Map(); // box -> { axis, pull, at, until, moved }
        var frame = 0;
        var frameAt = 0;
        var touchpadAt = -Infinity;
        var last = { time: -Infinity, box: null, axis: '', dir: 0, dest: 0, over: 0 };

        // Where a box is scrolled to, and the two ends (right to left, x runs from -max to 0).
        function reach(box, axis) {
            if (axis === 'y') return { pos: box.scrollTop, min: 0, max: box.scrollHeight - box.clientHeight };
            var max = box.scrollWidth - box.clientWidth;
            var rtl = window.getComputedStyle(box).direction === 'rtl';
            return { pos: box.scrollLeft, min: rtl ? -max : 0, max: rtl ? 0 : max };
        }

        // Positions are fractional on zoomed screens, so within a pixel counts as the end.
        function atEnd(box, axis, dir) {
            var r = reach(box, axis);
            return dir > 0 ? r.max - r.pos <= 1 : r.pos - r.min <= 1;
        }

        function scrolls(box, axis) {
            var r = reach(box, axis);
            return r.max - r.min > 1;
        }

        // The box this wheel turn belongs to: the nearest that can still move, or that keeps
        // its scrolling to itself. Everything at its end: the nearest one.
        function findBox(target, axis, dir) {
            var nearest = null;
            for (var el = target; el && el !== document.body && el !== root; el = el.parentElement) {
                if (!scrolls(el, axis)) continue;
                var style = window.getComputedStyle(el);
                if (!/auto|scroll/.test(axis === 'y' ? style.overflowY : style.overflowX)) continue;
                var keeps = (axis === 'y' ? style.overscrollBehaviorY : style.overscrollBehaviorX) !== 'auto';
                if (keeps || !atEnd(el, axis, dir)) return el;
                nearest = nearest || el;
            }
            // Behind an open dialog the page does not scroll.
            var locked = window.getComputedStyle(document.body).overflowY === 'hidden';
            if (locked || !scrolls(root, axis)) return nearest;
            return atEnd(root, axis, dir) ? nearest || root : root;
        }

        function stretch(pull, size) {
            var limit = Math.min(size * GIVE, LIMIT);
            return Math.sign(pull) * limit * (1 - 1 / (Math.abs(pull) * GIVE / limit + 1));
        }

        function place(box, band) {
            var parts = box === root ? [page] : Array.prototype.slice.call(box.children);
            var value = band.axis === 'y' ? '0 ' + -band.at + 'px' : -band.at + 'px 0';
            parts.forEach(function (el) {
                el.style.translate = value;
                band.moved.add(el);
            });
        }

        function step(now) {
            var dt = Math.max(0, Math.min(now - frameAt, 50)); // a frame can be stamped before the event
            frameAt = now;
            bands.forEach(function (band, box) {
                if (now > band.until) band.pull = 0;
                var size = band.axis === 'y' ? box.clientHeight : box.clientWidth;
                var target = band.pull && size ? stretch(band.pull, size) : 0;
                // Quick to follow the wheel, slower to come home.
                band.at += (target - band.at) * (1 - Math.exp(-dt / (band.pull ? 45 : 110)));
                if (!band.pull && Math.abs(band.at) < 0.3) {
                    band.moved.forEach(function (el) { el.style.translate = ''; });
                    bands.delete(box);
                } else {
                    place(box, band);
                }
            });
            frame = bands.size ? window.requestAnimationFrame(step) : 0;
        }

        function pull(box, axis, px) {
            if (box === root) {
                // Moving the page would drag along anything pinned to the window inside it.
                if (!page || page.querySelector('.cn-toast:not([hidden]), .cn-bodymap-tip:not([hidden])')) return;
                closeRowMenu(false);
            }
            var band = bands.get(box);
            if (!band) {
                band = { axis: axis, pull: 0, at: 0, until: 0, moved: new Set() };
                bands.set(box, band);
            }
            if (band.axis !== axis) return;
            band.pull = band.pull * px < 0 ? px : Math.max(-400, Math.min(400, band.pull + px));
            band.until = window.performance.now() + HOLD_MS;
            if (!frame) {
                frameAt = window.performance.now();
                frame = window.requestAnimationFrame(step);
            }
        }

        window.addEventListener('wheel', function (e) {
            if (calm.matches || e.ctrlKey || e.defaultPrevented) return;
            var lines = e.deltaMode === 1;
            var now = window.performance.now();
            var axis = e.shiftKey || Math.abs(e.deltaX) > Math.abs(e.deltaY) ? 'x' : 'y';
            var delta = (axis === 'x' && e.deltaX || e.deltaY) * (lines ? 33 : 1);
            if (!delta) return;

            // A wheel turns in whole notches of 120; a touchpad sends whatever it likes.
            var notch = axis === 'x' && e.wheelDeltaX || e.wheelDeltaY;
            if (!lines && notch % 120 !== 0) touchpadAt = now;
            if (now - touchpadAt < LATCH_MS) return;

            var dir = Math.sign(delta);
            var same = now - last.time < LATCH_MS && last.axis === axis && last.box && last.box.contains(e.target);
            var box = same ? last.box : findBox(e.target, axis, dir);
            if (!box) { last.box = null; return; }

            // The browser glides to where the wheel sent it, so count from there, not from
            // where the box is this instant.
            var r = reach(box, axis);
            var going = (same && last.dir === dir ? last.dest : r.pos) + delta;
            var dest = Math.max(r.min, Math.min(r.max, going));
            var over = going - dest;
            var waiting = same && last.dir === dir ? last.over : 0;
            last = { time: now, box: box, axis: axis, dir: dir, dest: dest, over: 0 };

            var band = bands.get(box);
            if (band && band.pull * dir < 0) band.pull = 0;
            if (!over) return;
            if (atEnd(box, axis, dir)) pull(box, axis, over + waiting);
            else last.over = over + waiting; // still gliding: give when it gets there
        }, { passive: true });

        window.addEventListener('scroll', function (e) {
            if (!last.over || e.target !== (last.box === root ? document : last.box)) return;
            if (!atEnd(last.box, last.axis, last.dir)) return;
            if (window.performance.now() - last.time < LATCH_MS) pull(last.box, last.axis, last.over);
            last.over = 0;
        }, { capture: true, passive: true });
    }

    // ---- Moving between pages ----------------------------------------------------
    // People lose their thread after about 400ms without an answer (the Doherty threshold).
    // A page that takes longer than this shows a thin line along the top until it arrives;
    // a quick one never flashes it.
    var PROGRESS_AFTER_MS = 300;

    // beforeunload, because it also hears form.submit() and location.href. It hears links
    // that leave the page where it is too: mailto:, and downloads, marked [data-download].
    function initPageProgress() {
        var line = null;
        var timer = 0;
        var staying = false;

        function clear() {
            window.clearTimeout(timer);
            if (line) line.remove();
            line = null;
        }

        document.addEventListener('click', function (e) {
            var link = e.target.closest('a[href]');
            staying = !!link && (link.hasAttribute('data-download') || !/^https?:$/.test(link.protocol));
        }, true);

        window.addEventListener('beforeunload', function (e) {
            if (staying) return;
            clear();
            timer = window.setTimeout(function () {
                // The user was asked about unsaved work, or a button already shows its spinner.
                if (e.defaultPrevented || document.querySelector('.is-loading')) return;
                line = document.createElement('div');
                line.className = 'page-progress';
                line.setAttribute('aria-hidden', 'true');
                document.body.appendChild(line);
                timer = window.setTimeout(clear, 30000); // stopped from the browser's toolbar
            }, PROGRESS_AFTER_MS);
        });

        document.addEventListener('keydown', function (e) { if (e.key === 'Escape') clear(); });
        window.addEventListener('pageshow', function (e) { if (e.persisted) clear(); });
    }

    // Resting the mouse on a menu link fetches its page, so the click has little left to wait
    // for. The browser keeps it in memory only (speculation rules; browsers without them load
    // on the click as before). Dropped on leaving the link or after a few seconds: a page
    // kept longer could show a booking list from before somebody changed it.
    function initMenuPreload() {
        var REST_MS = 80;
        var FRESH_MS = 10000;

        if (!window.HTMLScriptElement.supports || !window.HTMLScriptElement.supports('speculationrules')) return;
        var menu = document.getElementById('layout-menu');
        if (!menu) return;

        var rules = null;
        var timer = 0;

        function drop() {
            window.clearTimeout(timer);
            if (rules) rules.remove();
            rules = null;
        }

        Array.prototype.forEach.call(menu.querySelectorAll('a.menu-link[href]'), function (link) {
            link.addEventListener('pointerenter', function (e) {
                if (e.pointerType !== 'mouse' || link.href === location.href) return;
                drop();
                timer = window.setTimeout(function () {
                    rules = document.createElement('script');
                    rules.type = 'speculationrules';
                    rules.textContent = JSON.stringify({ prefetch: [{ urls: [link.href], eagerness: 'immediate' }] });
                    document.head.appendChild(rules);
                    timer = window.setTimeout(drop, FRESH_MS);
                }, REST_MS);
            });
            link.addEventListener('pointerleave', drop);
        });
    }

    // ---- Loading state for buttons -------------------------------------------
    // start(el) disables a button and shows a small spinner, in place of its icon if it
    // has one (the two crossfade); the returned function undoes it. A trigger that sits inside a "⋮" row menu
    // (already closed by the time it runs) passes the busy state to the menu's
    // own button, which is where focus went back to.
    function busyTarget(el) {
        if (!el) return null;
        var menu = el.closest && el.closest('[data-dt-menu]');
        if (menu && el.getAttribute('role') === 'menuitem') {
            return menu.querySelector('[data-dt-menu-toggle]') || el;
        }
        return el;
    }

    // Lays the spinner over the button's icon. False when there is no icon to cover.
    function coverIcon(el, spinner) {
        var icon = el.querySelector(':scope > svg');
        var at = icon && icon.getBoundingClientRect();
        if (!at || !at.width) return false;
        if (window.getComputedStyle(el).position === 'static') el.style.position = 'relative';
        var box = el.getBoundingClientRect();
        spinner.classList.add('spinner-over');
        spinner.style.left = (at.left - box.left - el.clientLeft + (at.width - 16) / 2) + 'px';
        spinner.style.top = (at.top - box.top - el.clientTop + (at.height - 16) / 2) + 'px';
        return true;
    }

    function startLoading(el) {
        el = busyTarget(el);
        if (!el || el.classList.contains('is-loading')) return function () { };
        el.classList.add('is-loading');
        el.setAttribute('aria-busy', 'true');
        var spinner = document.createElement('span');
        spinner.className = 'spinner spinner-sm';
        spinner.setAttribute('aria-hidden', 'true');
        var covers = coverIcon(el, spinner);
        el.insertBefore(spinner, el.firstChild);
        var wasDisabled = el.disabled;
        if ('disabled' in el) el.disabled = true;
        return function stop() {
            el.classList.remove('is-loading');
            el.removeAttribute('aria-busy');
            if (covers) {
                spinner.classList.add('is-leaving');
                window.setTimeout(function () { spinner.remove(); }, FADE_MS);
            } else {
                spinner.remove();
            }
            if ('disabled' in el) el.disabled = wasDisabled;
        };
    }

    // Every POST form shows the spinner on the button that submitted it, once
    // its own validation and confirm() have let the submit through. Disabling
    // waits a tick so the button is still part of the posted form data, and it
    // stops a second click from sending the form twice. GET forms (filters,
    // search) are left alone — the browser already shows the page loading.
    document.addEventListener('submit', function (e) {
        if (e.defaultPrevented) return;
        var form = e.target;
        if ((form.getAttribute('method') || 'get').toLowerCase() !== 'post') return;
        if (form.hasAttribute('data-no-loading')) return;
        var button = e.submitter || form.querySelector('[type="submit"]');
        if (!button) return;
        rememberPost(form, button);
        window.setTimeout(function () { startLoading(button); }, 0);
    });

    // Coming back with the browser's Back button restores the page from cache
    // with its buttons still busy — reset them.
    window.addEventListener('pageshow', function (e) {
        if (!e.persisted) return;
        Array.prototype.forEach.call(document.querySelectorAll('.is-loading'), function (el) {
            el.classList.remove('is-loading');
            el.removeAttribute('aria-busy');
            var spinner = el.querySelector(':scope > .spinner');
            if (spinner) el.removeChild(spinner);
            if ('disabled' in el) el.disabled = false;
        });
    });

    // ---- A password typed to confirm something -----------------------------------
    // The browser must not offer to save the management password, and it ignores
    // autocomplete="off". So the box has no name, and on submit its value moves to the
    // hidden field [data-moves-to] names, leaving the box empty. Runs after the form's
    // own checks, and not at all when they stop the submit.
    document.addEventListener('submit', function (e) {
        if (e.defaultPrevented) return;
        var boxes = e.target.querySelectorAll('input[data-moves-to]');
        Array.prototype.forEach.call(boxes, function (box) {
            e.target.elements.namedItem(box.getAttribute('data-moves-to')).value = box.value;
            box.value = '';
        });
    });

    // ---- Temporary PIN fields --------------------------------------------------
    // [data-pin-input] shows what is typed, so the manager can read it out. Arabic and
    // Persian digits become 0-9 as they are typed; anything else is dropped.
    document.addEventListener('input', function (e) {
        var field = e.target;
        if (!field.matches || !field.matches('[data-pin-input]')) return;
        var digits = field.value
            .replace(/[\u0660-\u0669]/g, function (d) { return String(d.charCodeAt(0) - 0x0660); })
            .replace(/[\u06F0-\u06F9]/g, function (d) { return String(d.charCodeAt(0) - 0x06F0); })
            .replace(/[^0-9]/g, '');
        if (digits !== field.value) field.value = digits;
    });

    window.plModal = {
        opened: onModalOpen,
        closed: onModalClose
    };
    window.plLoading = { start: startLoading };
    window.plConfirm = { pulse: pulse };
    window.plForm = {
        setFieldError: setFieldError,
        clearErrors: clearErrors,
        showFormError: showFormError,
        requireFields: requireFields
    };
})();

// The dashboard's empty cards link to the list pages with #new: open that page's create modal straight away.
window.addEventListener('load', function () {
    if (location.hash !== '#new') return;
    history.replaceState(null, '', location.pathname + location.search);
    var open = window.openPatientModal || window.openAppointmentModal;
    if (open) open();
});

// Logging out removes everything the idle lock (idle.js) kept for the next unlock:
// unsaved form values are patient data on a shared device.
(function () {
    'use strict';

    function clearKept() {
        try {
            var store = window.sessionStorage;
            Object.keys(store).forEach(function (key) {
                if (key.indexOf('pl-draft:') === 0) store.removeItem(key);
            });
        } catch (e) { /* storage blocked */ }
        try {
            window.localStorage.removeItem('pl-idle-activity');
            window.localStorage.removeItem('pl-idle-lock');
        } catch (e) { /* storage blocked */ }
    }

    document.addEventListener('submit', function (e) {
        var action = e.target && e.target.getAttribute ? e.target.getAttribute('action') : '';
        if (/\/auth\/logout\/?$/i.test(action || '')) clearKept();
    }, true);
}());
