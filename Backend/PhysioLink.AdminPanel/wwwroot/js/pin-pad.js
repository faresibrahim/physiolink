// The six-digit PIN pad (Views/Shared/_PinKeys.cshtml): the picker, the page that replaces
// a temporary PIN, and Settings. A PIN is kept in memory only until it is used; it is
// never put in a field, a URL or the console.
(function () {
    'use strict';

    var LENGTH = 6;

    // ٠-٩ (Arabic) and ۰-۹ (Persian) keyboards: the API accepts 0-9 only.
    function toDigit(key) {
        if (key.length !== 1) return null;
        if (key >= '0' && key <= '9') return key;
        var code = key.charCodeAt(0);
        if (code >= 0x0660 && code <= 0x0669) return String(code - 0x0660);
        if (code >= 0x06F0 && code <= 0x06F9) return String(code - 0x06F0);
        return null;
    }

    // panel:    the focusable element around the keys.
    // options:  isActive() - whether the keyboard belongs to the pad right now
    //           onComplete(pin) - the sixth digit was entered
    //           onEscape() - optional
    function create(panel, options) {
        var cells = panel.querySelector('.pin-cells');
        var count = panel.querySelector('[data-pin-count]');
        var message = panel.querySelector('.pin-message');
        var keys = Array.prototype.slice.call(panel.querySelectorAll('[data-pin-key]'));
        var pin = '';
        var busy = false;

        function render() {
            Array.prototype.forEach.call(cells.children, function (cell, i) {
                cell.classList.toggle('is-filled', i < pin.length);
                cell.classList.toggle('is-next', i === pin.length);
            });
            count.textContent = pin.length ? count.getAttribute('data-pin-count').replace('{0}', pin.length) : '';
        }

        // Empties the boxes, with a message or without. shake: the PIN was refused.
        function reset(text, shake) {
            pin = '';
            render();
            message.textContent = text || '';
            message.classList.remove('is-hint');
            cells.classList.remove('is-wrong');
            if (shake) {
                void cells.offsetWidth; // restart the animation
                cells.classList.add('is-wrong');
            }
        }

        // Something to know before typing, not an error.
        function hint(text) {
            message.textContent = text;
            message.classList.add('is-hint');
        }

        function setBusy(on) {
            busy = on;
            // A disabled key can't hold the focus, and the keyboard must keep working.
            if (on) panel.focus();
            keys.forEach(function (k) { k.disabled = on; });
            panel.setAttribute('aria-busy', String(on));
        }

        function press(key) {
            if (busy) return;
            cells.classList.remove('is-wrong');
            if (key === 'clear') pin = '';
            else if (key === 'back') pin = pin.slice(0, -1);
            else { pin += key; message.textContent = ''; }
            render();
            if (pin.length === LENGTH) options.onComplete(pin);
        }

        keys.forEach(function (k) {
            k.addEventListener('click', function () { press(k.getAttribute('data-pin-key')); });
        });

        document.addEventListener('keydown', function (e) {
            if (!options.isActive() || e.ctrlKey || e.metaKey || e.altKey) return;
            if (e.key === 'Escape' && options.onEscape) { options.onEscape(); return; }
            if (e.key === 'Backspace') { e.preventDefault(); press('back'); return; }
            if (e.key === 'Delete') { e.preventDefault(); press('clear'); return; }
            var digit = toDigit(e.key);
            // A key held down is one press.
            if (digit !== null) { e.preventDefault(); if (!e.repeat) press(digit); }
        });

        render();

        return { reset: reset, hint: hint, setBusy: setBusy, isBusy: function () { return busy; } };
    }

    window.plPinPad = { create: create };
})();
