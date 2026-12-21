// The assistant pane (Views/Shared/_AssistantPanel.cshtml). Each question goes to
// AssistantController.Send, which forwards it to the API as the unlocked profile.
// The model's words are not trusted: answers are built from DOM nodes and text, never
// innerHTML. Only a little formatting is understood (paragraphs, lists, **bold**).
// The conversation is not stored anywhere: it names patients, and devices are shared.
(function () {
    'use strict';

    var WIDE_KEY = 'plAssistantWide';
    var MAX_INPUT_HEIGHT = 160;

    function svg(paths, size) {
        var ns = 'http://www.w3.org/2000/svg';
        var el = document.createElementNS(ns, 'svg');
        el.setAttribute('width', size || 16);
        el.setAttribute('height', size || 16);
        el.setAttribute('viewBox', '0 0 24 24');
        el.setAttribute('fill', 'none');
        el.setAttribute('stroke', 'currentColor');
        el.setAttribute('stroke-width', '2');
        el.setAttribute('stroke-linecap', 'round');
        el.setAttribute('stroke-linejoin', 'round');
        el.setAttribute('aria-hidden', 'true');
        paths.forEach(function (d) {
            var p = document.createElementNS(ns, 'path');
            p.setAttribute('d', d);
            el.appendChild(p);
        });
        return el;
    }

    var COPY_ICON = ['M8 8h12v12H8z', 'M4 16V6a2 2 0 0 1 2-2h10'];
    var CHECK_ICON = ['M20 6 9 17l-5-5'];

    // **bold** inside a line; everything else stays plain text.
    function appendInline(el, line) {
        line.split(/(\*\*[^*]+\*\*)/).forEach(function (part) {
            if (!part) return;
            if (/^\*\*[^*]+\*\*$/.test(part)) {
                var strong = document.createElement('strong');
                strong.textContent = part.slice(2, -2);
                el.appendChild(strong);
            } else {
                el.appendChild(document.createTextNode(part));
            }
        });
    }

    // Blank lines split paragraphs; "- ", "* " and "1. " lines become lists;
    // a "# heading" line becomes a bold line.
    function renderAnswer(container, text) {
        var list = null;
        var para = null;
        text.replace(/\r\n/g, '\n').split('\n').forEach(function (line) {
            var item = line.match(/^\s*(?:[-*•]|(\d+)[.)])\s+(.*)$/);
            if (item) {
                var ordered = !!item[1];
                if (!list || (list.tagName === 'OL') !== ordered) {
                    list = document.createElement(ordered ? 'ol' : 'ul');
                    container.appendChild(list);
                }
                para = null;
                // Items follow the answer's direction, so a list stays one list.
                var li = document.createElement('li');
                appendInline(li, item[2]);
                list.appendChild(li);
                return;
            }
            list = null;
            if (!line.trim()) { para = null; return; }

            var heading = line.match(/^#{1,6}\s+(.*)$/);
            if (!para) {
                para = document.createElement('p');
                para.dir = 'auto';
                container.appendChild(para);
            } else {
                para.appendChild(document.createElement('br'));
            }
            appendInline(para, heading ? '**' + heading[1] + '**' : line);
        });
    }

    function init() {
        var pane = document.getElementById('plAssistant');
        if (!pane) return;

        var launcher = document.getElementById('plAssistantToggle');
        var body = document.getElementById('plAssistantBody');
        var welcome = document.getElementById('plAssistantWelcome');
        var list = document.getElementById('plAssistantMessages');
        var form = document.getElementById('plAssistantForm');
        var input = document.getElementById('plAssistantInput');
        var send = document.getElementById('plAssistantSend');
        var newChat = document.getElementById('plAssistantNew');
        var expand = document.getElementById('plAssistantExpand');
        var token = form.querySelector('input[name="__RequestVerificationToken"]').value;
        var text = pane.dataset;
        var pending = null;   // { controller, item } while a question is out

        // ---- Open, close, wide ----------------------------------------------

        function open() {
            pane.classList.add('is-open');
            document.body.classList.add('assistant-open');
            launcher.setAttribute('aria-expanded', 'true');
            launcher.hidden = true;
            input.focus();
        }

        function close() {
            pane.classList.remove('is-open');
            document.body.classList.remove('assistant-open');
            launcher.setAttribute('aria-expanded', 'false');
            launcher.hidden = false;
            launcher.focus();
        }

        function setWide(wide) {
            pane.classList.toggle('is-wide', wide);
            document.body.classList.toggle('assistant-wide', wide);
            expand.setAttribute('aria-pressed', wide ? 'true' : 'false');
            try { localStorage.setItem(WIDE_KEY, wide ? '1' : '0'); } catch (e) { /* private mode */ }
        }

        try { if (localStorage.getItem(WIDE_KEY) === '1') setWide(true); } catch (e) { /* private mode */ }

        // ---- Messages --------------------------------------------------------

        function scrollToEnd() {
            body.scrollTop = body.scrollHeight;
        }

        function hideWelcome() {
            welcome.hidden = true;
            newChat.disabled = false;
        }

        function addUser(question) {
            var li = document.createElement('li');
            li.className = 'assistant-msg assistant-msg-user';
            var bubble = document.createElement('div');
            bubble.className = 'assistant-bubble';
            bubble.dir = 'auto';
            bubble.textContent = question;
            li.appendChild(bubble);
            list.appendChild(li);
            scrollToEnd();
        }

        // The assistant's turn: its name, then what goes under it.
        function addTurn() {
            var li = document.createElement('li');
            li.className = 'assistant-msg assistant-msg-bot';
            var meta = document.createElement('div');
            meta.className = 'assistant-msg-meta';
            var logo = document.createElement('img');
            logo.src = text.logo;
            logo.alt = '';
            logo.width = 20;
            logo.height = 20;
            meta.appendChild(logo);
            meta.appendChild(document.createTextNode(text.name));
            li.appendChild(meta);
            var content = document.createElement('div');
            content.className = 'assistant-msg-content';
            li.appendChild(content);
            list.appendChild(li);
            scrollToEnd();
            return content;
        }

        function showThinking(content) {
            content.textContent = '';
            var dots = document.createElement('span');
            dots.className = 'assistant-typing';
            dots.setAttribute('role', 'status');
            dots.setAttribute('aria-label', text.thinking);
            for (var i = 0; i < 3; i++) dots.appendChild(document.createElement('span'));
            content.appendChild(dots);
        }

        function showAnswer(content, answer) {
            content.textContent = '';
            var prose = document.createElement('div');
            prose.className = 'assistant-answer';
            prose.dir = 'auto';
            renderAnswer(prose, answer);
            content.appendChild(prose);

            var actions = document.createElement('div');
            actions.className = 'assistant-msg-actions';
            var copy = document.createElement('button');
            copy.type = 'button';
            copy.className = 'icon-btn assistant-copy';
            copy.setAttribute('aria-label', text.copy);
            copy.title = text.copy;
            copy.appendChild(svg(COPY_ICON));
            copy.addEventListener('click', function () {
                if (!navigator.clipboard) return;
                navigator.clipboard.writeText(answer).then(function () {
                    copy.replaceChildren(svg(CHECK_ICON));
                    copy.setAttribute('aria-label', text.copied);
                    copy.title = text.copied;
                    setTimeout(function () {
                        copy.replaceChildren(svg(COPY_ICON));
                        copy.setAttribute('aria-label', text.copy);
                        copy.title = text.copy;
                    }, 1500);
                });
            });
            actions.appendChild(copy);
            content.appendChild(actions);
        }

        function showError(content, message, question) {
            content.textContent = '';
            var error = document.createElement('p');
            error.className = 'assistant-error';
            error.textContent = message;
            content.appendChild(error);
            var retry = document.createElement('button');
            retry.type = 'button';
            retry.className = 'btn btn-ghost btn-sm';
            retry.textContent = text.retry;
            retry.addEventListener('click', function () {
                if (pending) return;
                content.closest('li').remove();
                ask(question, false);
            });
            content.appendChild(retry);
        }

        // ---- Sending ---------------------------------------------------------

        function syncSend() {
            var busy = !!pending;
            send.classList.toggle('is-stop', busy);
            send.setAttribute('aria-label', busy ? text.stop : text.send);
            send.title = busy ? text.stop : text.send;
            send.disabled = !busy && !input.value.trim();
            list.setAttribute('aria-busy', busy ? 'true' : 'false');
        }

        async function ask(question, showQuestion) {
            if (pending) return;
            hideWelcome();
            if (showQuestion) addUser(question);
            var content = addTurn();
            showThinking(content);

            var controller = new AbortController();
            pending = { controller: controller, content: content };
            syncSend();

            try {
                var res = await fetch(text.sendUrl, {
                    method: 'POST',
                    headers: {
                        'Content-Type': 'application/json',
                        'Accept': 'application/json',
                        'RequestVerificationToken': token
                    },
                    body: JSON.stringify({ message: question }),
                    signal: controller.signal
                });
                // The session ended: reloading takes them to the picker or the login page.
                if (res.status === 401) { window.location.reload(); return; }
                var data = await res.json().catch(function () { return null; });
                if (!res.ok || !data) {
                    showError(content, (data && data.message) || text.error, question);
                } else {
                    showAnswer(content, data.text || '');
                }
            } catch (e) {
                if (e.name === 'AbortError') {
                    content.textContent = '';
                    var stopped = document.createElement('p');
                    stopped.className = 'assistant-stopped';
                    stopped.textContent = text.stopped;
                    content.appendChild(stopped);
                } else {
                    showError(content, text.error, question);
                }
            } finally {
                if (pending && pending.controller === controller) pending = null;
                syncSend();
                scrollToEnd();
            }
        }

        function stop() {
            if (pending) pending.controller.abort();
        }

        function reset() {
            stop();
            pending = null;
            list.replaceChildren();
            welcome.hidden = false;
            newChat.disabled = true;
            input.value = '';
            fitInput();
            syncSend();
            input.focus();
        }

        // The box grows with what is typed, up to a few lines, then scrolls.
        function fitInput() {
            input.style.height = 'auto';
            input.style.height = Math.min(input.scrollHeight, MAX_INPUT_HEIGHT) + 'px';
            input.style.overflowY = input.scrollHeight > MAX_INPUT_HEIGHT ? 'auto' : 'hidden';
        }

        // ---- Wiring ----------------------------------------------------------

        launcher.addEventListener('click', open);
        document.getElementById('plAssistantClose').addEventListener('click', close);
        newChat.addEventListener('click', reset);
        expand.addEventListener('click', function () { setWide(!pane.classList.contains('is-wide')); });
        pane.addEventListener('keydown', function (e) {
            if (e.key === 'Escape') close();
        });

        form.addEventListener('submit', function (e) {
            e.preventDefault();
            if (pending) { stop(); return; }
            var question = input.value.trim();
            if (!question) return;
            input.value = '';
            fitInput();
            ask(question, true);
        });

        // Enter sends; Shift+Enter starts a new line.
        input.addEventListener('keydown', function (e) {
            if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) {
                e.preventDefault();
                if (!pending && input.value.trim()) form.requestSubmit();
            }
        });
        input.addEventListener('input', function () {
            fitInput();
            syncSend();
        });

        welcome.addEventListener('click', function (e) {
            var prompt = e.target.closest('[data-prompt]');
            if (prompt) ask(prompt.textContent.trim(), true);
        });

        window.plAssistant = { open: open, close: close, reset: reset };
    }

    document.addEventListener('DOMContentLoaded', init);
})();
