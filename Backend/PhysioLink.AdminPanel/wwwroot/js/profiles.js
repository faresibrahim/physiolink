// The profile picker: the therapists' PIN pad (Index) and the owners' password form
// (Management). Both post to /profiles/{id}/unlock. A PIN stays in memory only until it
// is sent; it is never put in a field, a URL or the console.
(function () {
    'use strict';

    var cfg = window.ppConfig;
    if (!cfg) return;

    var EMPTY_ID = '00000000-0000-0000-0000-000000000000';

    // Resolves to { redirectUrl }, { code } or { reloading: true }.
    function unlock(profileId, secret, keepSignedIn) {
        return fetch(cfg.unlockUrl.replace(EMPTY_ID, encodeURIComponent(profileId)), {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
                'Content-Type': 'application/json',
                'Accept': 'application/json',
                // Any form's token will do: the header's Log out and language forms have one.
                'RequestVerificationToken': document.querySelector('input[name="__RequestVerificationToken"]').value
            },
            body: JSON.stringify({ secret: secret, keepSignedIn: keepSignedIn })
        }).then(function (res) {
            return res.json().catch(function () { return {}; }).then(function (body) {
                // The clinic login ran out (401), or this page is older than the current
                // sign-in (a 400 with no code): loading it again leads to the right place.
                if (res.status === 401 || (res.status === 400 && !body.code)) {
                    window.location.reload();
                    return { reloading: true };
                }
                return res.ok && body.redirectUrl ? body : { code: body.code || 'failed' };
            });
        }).catch(function () { return { code: 'network' }; });
    }

    function markLocked(tile) {
        tile.setAttribute('data-locked', 'true');
        var badge = tile.querySelector('.pp-lock');
        if (badge) badge.hidden = false;
    }

    // ٠-٩ (Arabic) and ۰-۹ (Persian) keyboards: the API accepts 0-9 only.
    function toDigit(key) {
        if (key.length !== 1) return null;
        if (key >= '0' && key <= '9') return key;
        var code = key.charCodeAt(0);
        if (code >= 0x0660 && code <= 0x0669) return String(code - 0x0660);
        if (code >= 0x06F0 && code <= 0x06F9) return String(code - 0x06F0);
        return null;
    }

    // ── Therapists: PIN pad ──────────────────────────────────────────────────
    function initPinPad() {
        var modal = document.getElementById('pinModal');
        if (!modal) return;

        var LENGTH = 6;
        var panel = modal.querySelector('.pin-modal');
        var dots = document.getElementById('pinDots');
        var count = document.getElementById('pinCount');
        var message = document.getElementById('pinMessage');
        var keep = document.getElementById('pinKeep');
        var keys = Array.prototype.slice.call(modal.querySelectorAll('[data-pin-key]'));
        var pin = '';
        var busy = false;
        var tile = null;

        function isOpen() { return modal.classList.contains('modal-visible'); }

        function render() {
            Array.prototype.forEach.call(dots.children, function (dot, i) {
                dot.classList.toggle('is-filled', i < pin.length);
            });
            count.textContent = pin.length ? cfg.i18n.count.replace('{0}', pin.length) : '';
        }

        function setBusy(on) {
            busy = on;
            // A disabled key can't hold the focus, and the keyboard must keep working.
            if (on) panel.focus();
            keys.forEach(function (k) { k.disabled = on; });
            panel.setAttribute('aria-busy', String(on));
        }

        function open(target) {
            tile = target;
            pin = '';
            document.getElementById('pinName').textContent = tile.getAttribute('data-name');
            document.getElementById('pinInitials').textContent = tile.getAttribute('data-initials');
            // Locked when this page loaded. The PIN can be tried anyway: a manager may
            // have unlocked it since.
            message.textContent = tile.getAttribute('data-locked') === 'true' ? cfg.i18n.locked : '';
            dots.classList.remove('is-wrong');
            keep.checked = false;
            render();
            modal.classList.add('modal-visible');
            window.plModal.opened(modal);
            window.requestAnimationFrame(function () { panel.focus(); });
        }

        function close() {
            if (busy) return;
            pin = '';
            render();
            modal.classList.remove('modal-visible');
            window.plModal.closed(modal);
        }

        function fail(code) {
            pin = '';
            render();
            message.textContent = cfg.i18n[code] || cfg.i18n.failed;
            if (code === 'locked') markLocked(tile);
            if (code === 'wrong' || code === 'locked') {
                dots.classList.remove('is-wrong');
                void dots.offsetWidth; // restart the shake
                dots.classList.add('is-wrong');
            }
            setBusy(false);
        }

        function submit() {
            setBusy(true);
            unlock(tile.getAttribute('data-pin-profile'), pin, keep.checked).then(function (result) {
                if (result.reloading) return;
                if (result.redirectUrl) { window.location.replace(result.redirectUrl); return; }
                fail(result.code);
            });
        }

        function press(key) {
            if (busy) return;
            dots.classList.remove('is-wrong');
            if (key === 'clear') pin = '';
            else if (key === 'back') pin = pin.slice(0, -1);
            else if (pin.length < LENGTH) { pin += key; message.textContent = ''; }
            render();
            if (pin.length === LENGTH) submit();
        }

        Array.prototype.forEach.call(document.querySelectorAll('[data-pin-profile]'), function (t) {
            t.addEventListener('click', function () { open(t); });
        });
        keys.forEach(function (k) {
            k.addEventListener('click', function () { press(k.getAttribute('data-pin-key')); });
        });
        Array.prototype.forEach.call(modal.querySelectorAll('[data-pin-close]'), function (b) {
            b.addEventListener('click', close);
        });
        modal.addEventListener('mousedown', function (e) { if (e.target === modal) close(); });

        document.addEventListener('keydown', function (e) {
            if (!isOpen() || e.ctrlKey || e.metaKey || e.altKey) return;
            if (e.key === 'Escape') { close(); return; }
            if (e.key === 'Backspace') { e.preventDefault(); press('back'); return; }
            if (e.key === 'Delete') { e.preventDefault(); press('clear'); return; }
            var digit = toDigit(e.key);
            // A key held down is one press.
            if (digit !== null) { e.preventDefault(); if (!e.repeat) press(digit); }
        });
    }

    // ── Owners: password ─────────────────────────────────────────────────────
    function initManagement() {
        var form = document.getElementById('mgmtForm');
        if (!form) return;

        var input = document.getElementById('mgmtEntry');
        var message = document.getElementById('mgmtMessage');
        var keep = document.getElementById('mgmtKeep');
        var submitBtn = document.getElementById('mgmtSubmit');
        var show = document.getElementById('mgmtShow');
        var tiles = Array.prototype.slice.call(document.querySelectorAll('[data-mgmt-profile]'));
        var selected = null;

        function say(text) {
            message.textContent = text;
            if (text) input.setAttribute('aria-invalid', 'true');
            else input.removeAttribute('aria-invalid');
        }

        function select(tile) {
            selected = tile;
            tiles.forEach(function (t) { t.setAttribute('aria-pressed', String(t === tile)); });
            form.hidden = false;
            input.value = '';
            keep.checked = false;
            say(tile.getAttribute('data-locked') === 'true' ? cfg.i18n.locked : '');
            input.focus();
        }

        tiles.forEach(function (t) {
            t.addEventListener('click', function () { select(t); });
        });
        // With a single owner there is nothing to choose.
        if (tiles.length === 1 && !tiles[0].disabled) select(tiles[0]);

        show.addEventListener('click', function () {
            var visible = input.type === 'password';
            input.type = visible ? 'text' : 'password';
            show.setAttribute('aria-pressed', String(visible));
            show.setAttribute('aria-label', visible ? show.dataset.labelHide : show.dataset.labelShow);
        });

        input.addEventListener('input', function () { say(''); });

        form.addEventListener('submit', function (e) {
            e.preventDefault();
            if (!selected) return;
            if (!input.value) { say(cfg.i18n.required); input.focus(); return; }

            say('');
            var stop = window.plLoading.start(submitBtn);
            unlock(selected.getAttribute('data-mgmt-profile'), input.value, keep.checked).then(function (result) {
                if (result.reloading) return;
                input.value = '';
                if (result.redirectUrl) { window.location.replace(result.redirectUrl); return; }
                stop();
                say(cfg.i18n[result.code] || cfg.i18n.failed);
                if (result.code === 'locked') markLocked(selected);
                input.focus();
            });
        });
    }

    function init() {
        initPinPad();
        initManagement();

        // Back from the panel: a page restored from the browser's cache must not still
        // hold an open pad, or tiles from before.
        window.addEventListener('pageshow', function (e) { if (e.persisted) window.location.reload(); });
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();
