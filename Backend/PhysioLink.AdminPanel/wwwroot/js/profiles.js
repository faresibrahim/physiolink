// The profile picker: the therapists' PIN pad (Index) and the owners' password form
// (Management). Both post to /profiles/{id}/unlock. The pad itself is pin-pad.js.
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
        Array.prototype.forEach.call(tile.querySelectorAll('[data-lock-mark]'), function (m) { m.hidden = false; });
    }

    // ── Therapists: PIN pad ──────────────────────────────────────────────────
    function initPinPad() {
        var modal = document.getElementById('pinModal');
        if (!modal) return;

        var panel = modal.querySelector('.pin-modal');
        var keep = document.getElementById('pinKeep');
        var tile = null;
        var pad = window.plPinPad.create(panel, {
            isActive: function () { return modal.classList.contains('modal-visible'); },
            onComplete: submit,
            onEscape: close
        });

        function open(target) {
            tile = target;
            document.getElementById('pinName').textContent = tile.getAttribute('data-name');
            document.getElementById('pinAvatar').replaceChildren(tile.querySelector('.pp-avatar').cloneNode(true));
            // Locked when this page loaded. The PIN can be tried anyway: a manager may
            // have unlocked it since.
            pad.reset();
            if (tile.getAttribute('data-locked') === 'true') pad.hint(cfg.i18n.lockedHint);
            keep.checked = false;
            // Safari doesn't focus a button that is clicked; closing returns the focus here.
            tile.focus();
            modal.classList.add('modal-visible');
            window.plModal.opened(modal);
            window.requestAnimationFrame(function () { panel.focus(); });
        }

        function close() {
            if (pad.isBusy()) return;
            pad.reset();
            modal.classList.remove('modal-visible');
            window.plModal.closed(modal);
        }

        function submit(pin) {
            pad.setBusy(true);
            unlock(tile.getAttribute('data-pin-profile'), pin, keep.checked).then(function (result) {
                if (result.reloading) return;
                if (result.redirectUrl) { window.location.replace(result.redirectUrl); return; }
                if (result.code === 'locked') markLocked(tile);
                pad.reset(cfg.i18n[result.code] || cfg.i18n.failed, result.code === 'wrong' || result.code === 'locked');
                pad.setBusy(false);
            });
        }

        Array.prototype.forEach.call(document.querySelectorAll('[data-pin-profile]'), function (t) {
            t.addEventListener('click', function () { open(t); });
        });
        Array.prototype.forEach.call(modal.querySelectorAll('[data-pin-close]'), function (b) {
            b.addEventListener('click', close);
        });
        modal.addEventListener('mousedown', function (e) { if (e.target === modal) close(); });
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
