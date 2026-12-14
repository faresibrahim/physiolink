// Replacing one's own PIN (three steps on the pad) or management password (a form). Used
// by /profiles/change-secret, where a temporary one must be replaced, and by Settings.
// Nothing typed here is ever stored.
(function () {
    'use strict';

    var cfg = window.csConfig;
    if (!cfg) return;

    var ABOUT_THE_NEW_ONE = ['weak_secret', 'same_secret', 'invalid_secret'];

    // Resolves to { redirectUrl }, { code } or { reloading: true }.
    function change(currentSecret, newSecret) {
        return fetch(cfg.url, {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
                'Content-Type': 'application/json',
                'Accept': 'application/json',
                // Any form's token will do: the header always has one.
                'RequestVerificationToken': document.querySelector('input[name="__RequestVerificationToken"]').value
            },
            body: JSON.stringify({ currentSecret: currentSecret, newSecret: newSecret })
        }).then(function (res) {
            return res.json().catch(function () { return {}; }).then(function (body) {
                // The profile's session is over (401), or another profile is open by now
                // (a 400 with no code): loading the page again leads to the right place.
                if (res.status === 401 || (res.status === 400 && !body.code)) {
                    window.location.reload();
                    return { reloading: true };
                }
                return res.ok && body.redirectUrl ? body : { code: body.code || 'failed' };
            });
        }).catch(function () { return { code: 'network' }; });
    }

    function textOf(code) { return cfg.i18n[code] || cfg.i18n.failed; }

    // ── PIN: current, new, new again ─────────────────────────────────────────

    // The same rule as ProfileSecretRules.IsWeakPin. The API has the last word; asking
    // here saves typing a bad one twice.
    function isWeak(pin) {
        var step = pin.charCodeAt(1) - pin.charCodeAt(0);
        if (Math.abs(step) > 1) return false;
        for (var i = 2; i < pin.length; i++) {
            if (pin.charCodeAt(i) - pin.charCodeAt(i - 1) !== step) return false;
        }
        return true;
    }

    function initPin() {
        var panel = document.querySelector('[data-change-pin]');
        if (!panel) return;

        var modal = document.getElementById('changePinModal'); // Settings only
        var stepText = panel.querySelector('[data-change-step]');
        var prompt = panel.querySelector('[data-change-prompt]');
        var prompts = [cfg.i18n.askCurrent, cfg.i18n.askNew, cfg.i18n.askAgain];
        var step = 0;
        var current = '';
        var chosen = '';
        var pad = window.plPinPad.create(panel, {
            isActive: function () { return !modal || modal.classList.contains('modal-visible'); },
            onComplete: next,
            onEscape: modal ? close : null
        });

        function go(to, message, shake) {
            step = to;
            if (to === 0) current = '';
            if (to < 2) chosen = '';
            stepText.textContent = cfg.i18n.step.replace('{0}', to + 1);
            prompt.textContent = prompts[to];
            pad.reset(message, shake);
        }

        function next(pin) {
            if (step === 0) {
                current = pin;
                go(1);
            } else if (step === 1) {
                if (pin === current) { go(1, textOf('same_secret'), true); return; }
                if (isWeak(pin)) { go(1, textOf('weak_secret'), true); return; }
                chosen = pin;
                go(2);
            } else if (pin !== chosen) {
                go(1, cfg.i18n.mismatch, true);
            } else {
                send();
            }
        }

        function send() {
            pad.setBusy(true);
            change(current, chosen).then(function (result) {
                if (result.reloading) return;
                if (result.redirectUrl) { window.location.replace(result.redirectUrl); return; }
                // Back to the step that has to be typed again.
                go(ABOUT_THE_NEW_ONE.indexOf(result.code) >= 0 ? 1 : 0, textOf(result.code),
                    result.code !== 'failed' && result.code !== 'network');
                pad.setBusy(false);
            });
        }

        function close() {
            if (pad.isBusy()) return;
            go(0);
            modal.classList.remove('modal-visible');
            window.plModal.closed(modal);
        }

        go(0);
        if (!modal) { panel.focus(); return; }

        document.getElementById('changePinOpen').addEventListener('click', function () {
            go(0);
            modal.classList.add('modal-visible');
            window.plModal.opened(modal);
            window.requestAnimationFrame(function () { panel.focus(); });
        });
        modal.querySelector('[data-pin-close]').addEventListener('click', close);
        modal.addEventListener('mousedown', function (e) { if (e.target === modal) close(); });
    }

    // ── Management password: a form ──────────────────────────────────────────
    function initPassword() {
        var form = document.getElementById('changePasswordForm');
        if (!form) return;

        var current = document.getElementById('csCurrent');
        var chosen = document.getElementById('csNew');
        var again = document.getElementById('csAgain');
        var inputs = [current, chosen, again];
        var submitBtn = form.querySelector('button[type="submit"]');

        function say(input, text) {
            document.getElementById(input.getAttribute('aria-describedby')).textContent = text;
            input.classList.toggle('input-validation-error', !!text);
            if (text) input.setAttribute('aria-invalid', 'true');
            else input.removeAttribute('aria-invalid');
        }

        function refuse(input, text) { say(input, text); input.focus(); }

        inputs.forEach(function (input) {
            input.addEventListener('input', function () { say(input, ''); });
        });

        form.addEventListener('submit', function (e) {
            e.preventDefault();
            inputs.forEach(function (input) { say(input, ''); });

            if (!current.value) { refuse(current, cfg.i18n.currentRequired); return; }
            if (chosen.value.trim().length < cfg.minLength) { refuse(chosen, textOf('invalid_secret')); return; }
            if (chosen.value === current.value) { refuse(chosen, textOf('same_secret')); return; }
            if (again.value !== chosen.value) { refuse(again, cfg.i18n.mismatch); return; }

            var stop = window.plLoading.start(submitBtn);
            change(current.value, chosen.value).then(function (result) {
                if (result.reloading) return;
                if (result.redirectUrl) { form.reset(); window.location.replace(result.redirectUrl); return; }
                stop();
                if (ABOUT_THE_NEW_ONE.indexOf(result.code) >= 0) { refuse(chosen, textOf(result.code)); return; }
                if (result.code === 'wrong_secret') current.value = '';
                refuse(current, textOf(result.code));
            });
        });
    }

    function init() { initPin(); initPassword(); }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();
