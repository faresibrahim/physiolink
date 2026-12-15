// Locks a shared device. After a few minutes with no mouse, keyboard or touch (in any
// tab of this browser) the profile closes and the picker comes back. Thirty seconds
// before that, a prompt asks "Still there?". Rendered only for an unlocked profile
// that did not tick "Keep me signed in" (Views/Shared/_IdleLock.cshtml).
//
// Unsaved work is not thrown away: the note editor saves its draft first, and any other
// form with typed changes is kept in sessionStorage under the profile's id, then put
// back when the same profile opens that page again. It is patient data on a shared
// device, so it is removed when it is restored and when anyone logs out (site.js).
(function () {
    'use strict';

    var DRAFT_PREFIX = 'pl-draft:';
    var ACTIVITY_KEY = 'pl-idle-activity';
    var LOCK_KEY = 'pl-idle-lock';
    var KEEPALIVE_EVERY_MS = 90 * 1000;   // the API needs 60+ seconds between refreshes
    var FLUSH_WAIT_MS = 5000;
    var DRAFT_MAX_AGE_MS = 8 * 60 * 60 * 1000;   // an old draft is dropped, not restored

    function read(store, key) {
        try { return store.getItem(key); } catch (e) { return null; }
    }
    function write(store, key, value) {
        try { store.setItem(key, value); return true; } catch (e) { return false; }
    }
    function remove(store, key) {
        try { store.removeItem(key); } catch (e) { /* storage blocked */ }
    }
    function local() { try { return window.localStorage; } catch (e) { return null; } }
    function session() { try { return window.sessionStorage; } catch (e) { return null; } }

    function init() {
        var root = document.getElementById('plIdle');
        if (!root) return;

        var profileId = root.getAttribute('data-profile');
        var idleMs = Number(root.getAttribute('data-idle-seconds')) * 1000;
        var warnMs = Number(root.getAttribute('data-warn-seconds')) * 1000;
        var token = root.querySelector('input[name="__RequestVerificationToken"]').value;
        var card = root.querySelector('.idle-lock-card');
        var countEl = document.getElementById('plIdleCount');
        var unsavedEl = document.getElementById('plIdleUnsaved');
        var ls = local();
        var ss = session();

        var lastActivity = Date.now();
        var lastKeepAlive = Date.now();
        var locking = false;
        var warning = false;
        var dirtyForms = [];

        // ── restoring what was kept before the last lock ───────────────────
        restoreDraft();

        // ── activity ───────────────────────────────────────────────────────
        function noteActivity() {
            var now = Date.now();
            if (warning) return;     // once the prompt shows, only its button counts
            if (now - lastActivity < 1000) return;
            lastActivity = now;
            if (ls) write(ls, ACTIVITY_KEY, String(now));
            if (now - lastKeepAlive >= KEEPALIVE_EVERY_MS) keepAlive();
        }
        ['mousemove', 'mousedown', 'keydown', 'touchstart', 'scroll', 'wheel'].forEach(function (name) {
            document.addEventListener(name, noteActivity, { passive: true, capture: true });
        });

        // Another tab of this browser: its activity counts, and so does its lock.
        window.addEventListener('storage', function (e) {
            if (e.key === ACTIVITY_KEY && e.newValue) {
                var at = Number(e.newValue);
                if (at > lastActivity) lastActivity = at;
                if (warning && Date.now() - at < idleMs - warnMs) hideWarning();
            } else if (e.key === LOCK_KEY && e.newValue && !locking) {
                locking = true;
                window.location.href = root.getAttribute('data-picker-url');
            }
        });

        function post(url) {
            return fetch(url, {
                method: 'POST',
                credentials: 'same-origin',
                headers: { 'RequestVerificationToken': token },
                redirect: 'manual'
            });
        }

        function keepAlive() {
            lastKeepAlive = Date.now();
            post(root.getAttribute('data-keepalive-url')).then(function (res) {
                // 401: the session already ended (another device changed the PIN, the
                // owner removed the profile, or the API's own idle limit ran out).
                if (res.status === 401) lock(false);
            }).catch(function () { /* offline: the next ping tries again */ });
        }

        // ── the prompt ─────────────────────────────────────────────────────
        function showWarning() {
            warning = true;
            unsavedEl.hidden = !hasUnsavedWork();
            root.hidden = false;
            document.body.classList.add('idle-lock-open');
            card.focus();
        }
        function hideWarning() {
            warning = false;
            root.hidden = true;
            document.body.classList.remove('idle-lock-open');
        }
        document.getElementById('plIdleStay').addEventListener('click', function () {
            hideWarning();
            lastActivity = Date.now();
            if (ls) write(ls, ACTIVITY_KEY, String(lastActivity));
            keepAlive();
        });
        document.getElementById('plIdleNow').addEventListener('click', function () { lock(true); });

        setInterval(function () {
            if (locking) return;
            var idleFor = Date.now() - lastActivity;
            if (idleFor >= idleMs) { lock(true); return; }
            if (idleFor >= idleMs - warnMs) {
                if (!warning) showWarning();
                countEl.textContent = String(Math.max(0, Math.ceil((idleMs - idleFor) / 1000)));
            }
        }, 1000);

        // ── unsaved work ───────────────────────────────────────────────────
        // Which forms have typed changes. The note editor is left out: it saves itself.
        document.addEventListener('input', function (e) {
            var form = e.target && e.target.form;
            if (!form || isIgnored(form)) return;
            if (dirtyForms.indexOf(form) === -1) dirtyForms.push(form);
        }, true);
        document.addEventListener('submit', function (e) {
            var at = dirtyForms.indexOf(e.target);
            if (at !== -1) dirtyForms.splice(at, 1);
        }, true);

        function isIgnored(form) {
            return form.id === 'cnEditorForm' || form.hasAttribute('data-idle-ignore')
                || (form.method || '').toLowerCase() === 'get';
        }

        function hasUnsavedWork() {
            var hook = window.plIdleHook;
            return dirtyForms.length > 0 || !!(hook && hook.dirty && hook.dirty());
        }

        function fieldKey(el) { return el.name || el.id || ''; }
        function keptField(el) {
            if (!fieldKey(el) || el.disabled) return false;
            var type = (el.type || '').toLowerCase();
            if (type === 'password' || type === 'hidden' || type === 'file' || type === 'submit' || type === 'button') return false;
            return fieldKey(el).indexOf('__') !== 0;
        }

        function snapshot() {
            var all = Array.prototype.slice.call(document.forms);
            var kept = [];
            dirtyForms.forEach(function (form) {
                var index = all.indexOf(form);
                if (index === -1) return;
                var fields = [];
                Array.prototype.forEach.call(form.elements, function (el) {
                    if (!keptField(el)) return;
                    var type = (el.type || '').toLowerCase();
                    if (type === 'checkbox' || type === 'radio')
                        fields.push({ k: fieldKey(el), v: el.value, c: el.checked });
                    else
                        fields.push({ k: fieldKey(el), v: el.value });
                });
                kept.push({ i: index, f: fields });
            });
            return kept;
        }

        function saveDraft() {
            if (!ss || !dirtyForms.length) return;
            var forms = snapshot();
            if (!forms.length) return;
            write(ss, DRAFT_PREFIX + profileId, JSON.stringify({
                path: window.location.pathname + window.location.search,
                savedAt: Date.now(),
                forms: forms
            }));
        }

        function restoreDraft() {
            if (!ss) return;
            var raw = read(ss, DRAFT_PREFIX + profileId);
            if (!raw) return;

            var draft;
            try { draft = JSON.parse(raw); } catch (e) { remove(ss, DRAFT_PREFIX + profileId); return; }
            var here = window.location.pathname + window.location.search;

            if (!draft.savedAt || Date.now() - draft.savedAt > DRAFT_MAX_AGE_MS) {
                remove(ss, DRAFT_PREFIX + profileId);
                return;
            }

            if (draft.path !== here) {
                showBar(root.getAttribute('data-resume-text'), root.getAttribute('data-resume-link'), draft.path);
                return;
            }

            var all = document.forms;
            (draft.forms || []).forEach(function (kept) {
                var form = all[kept.i];
                if (!form) return;
                (kept.f || []).forEach(function (field) {
                    var matches = Array.prototype.filter.call(form.elements, function (el) { return fieldKey(el) === field.k; });
                    matches.forEach(function (el) {
                        var type = (el.type || '').toLowerCase();
                        if (type === 'checkbox' || type === 'radio') {
                            if (el.value === field.v) el.checked = !!field.c;
                        } else {
                            el.value = field.v;
                        }
                        el.dispatchEvent(new Event('input', { bubbles: true }));
                        el.dispatchEvent(new Event('change', { bubbles: true }));
                    });
                });
            });
            remove(ss, DRAFT_PREFIX + profileId);
            showBar(root.getAttribute('data-restore-text'));
        }

        function showBar(text, linkText, href) {
            var bar = document.createElement('div');
            bar.className = 'alert alert-info alert-dismissible idle-restored';
            bar.setAttribute('role', 'status');
            bar.appendChild(document.createTextNode(text + ' '));
            if (linkText && href) {
                var link = document.createElement('a');
                link.href = href;
                link.textContent = linkText;
                bar.appendChild(link);
            }
            var close = document.createElement('button');
            close.type = 'button';
            close.className = 'alert-dismiss';
            close.setAttribute('aria-label', root.getAttribute('data-dismiss-text'));
            close.addEventListener('click', function () { bar.remove(); });
            bar.appendChild(close);
            var host = document.querySelector('#main-content, .pp-main') || document.body;
            host.insertBefore(bar, host.firstChild);
        }

        // ── locking ────────────────────────────────────────────────────────
        function lock(saveFirst) {
            if (locking) return;
            locking = true;
            window.plIdleLocking = true;      // the editor's "leave this page?" prompt stays quiet
            hideWarning();

            var hook = window.plIdleHook;
            var flush = saveFirst && hook && hook.flush ? hook.flush() : Promise.resolve(true);
            var timeout = new Promise(function (resolve) { setTimeout(function () { resolve(false); }, FLUSH_WAIT_MS); });

            Promise.race([Promise.resolve(flush).catch(function () { return false; }), timeout]).then(function () {
                if (saveFirst) saveDraft();
                if (ls) write(ls, LOCK_KEY, String(Date.now()));
                return post(root.getAttribute('data-switch-url')).catch(function () { /* the picker still opens */ });
            }).then(function () {
                window.location.href = root.getAttribute('data-picker-url');
            });
        }
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
}());
