// The assistant pane (Views/Shared/_AssistantPanel.cshtml). Each question goes to
// AssistantController.Send, which forwards it to the API as the unlocked profile.
// The model's words are not trusted: answers are built from DOM nodes and text, never
// innerHTML. Only a little formatting is understood (paragraphs, lists, **bold**).
// The conversation is not stored anywhere: it names patients, and devices are shared. The
// last few questions and answers live in this page only (chat below) and go back with each
// new question, so follow-ups work; New chat or leaving the page forgets them.
// A reply can carry proposals: cards Sina prepared. Nothing is saved until the user
// presses a card's button, which posts to AssistantController.Assign (the same API call as
// the patient page's assign form), AssistantController.Decide (the same calls as the
// Requests page's Accept and Reject) or AssistantController.Openings (the schedule grid's).
(function () {
    'use strict';

    var WIDE_KEY = 'plAssistantWide';
    var VOICE_LANG_KEY = 'plAssistantVoiceLang';
    // One language per recording. Arabic tries the Palestinian locale first; a browser
    // that doesn't know it gets the next one.
    var VOICE_LOCALES = { ar: ['ar-PS', 'ar-JO', 'ar-SA'], en: ['en-US'] };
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

    // The API's limits (AssignmentLimits), as on the patient page's assign form.
    var ASSIGN_FIELDS = [
        { key: 'sets', label: 'sets', min: 1, max: 20 },
        { key: 'reps', label: 'reps', min: 1, max: 100 },
        { key: 'frequencyPerWeek', label: 'perWeek', min: 1, max: 7 },
        { key: 'durationMinutes', label: 'minutes', min: 1, max: 120 }
    ];
    var CHECK_ICON = ['M20 6 9 17l-5-5'];

    // Request cards come five at a time (AssistantController.RequestPageSize).
    var PAGE_SIZE = 5;

    // The API's AssistantHistory limits: five questions with their answers.
    var MAX_HISTORY_TURNS = 10;
    var MAX_HISTORY_TEXT = 4000;
    var MAX_HISTORY_TOTAL = 16000;

    // Sina's orb. The player is fetched the first time it is needed, not on every page.
    // lottie_svg, not lottie_light: the light build drops the orb's blur and tint.
    var PLAYER_SRC = 'https://cdn.jsdelivr.net/npm/lottie-web@5.13.0/build/player/lottie_svg.min.js';
    var PLAYER_HASH = 'sha384-gZgJkD8f0KpQuQBM0SDQkaRCoUcn9/VgbtdgMrQUkv7uvR3cO+GXoFo4EUeMEl3f';
    // The orb only fills the middle of its canvas.
    var ORB_VIEWBOX = '145 148 414 414';
    var ORB_STILL_FRAME = 30;   // shown when the device asks for reduced motion
    var playerLoading = null;

    function loadPlayer() {
        if (!playerLoading) {
            playerLoading = new Promise(function (resolve, reject) {
                var script = document.createElement('script');
                script.src = PLAYER_SRC;
                script.integrity = PLAYER_HASH;
                script.crossOrigin = 'anonymous';
                script.onload = function () { resolve(window.lottie); };
                script.onerror = function () {
                    playerLoading = null;   // the next orb tries again
                    script.remove();
                    reject(new Error('player'));
                };
                document.head.appendChild(script);
            });
        }
        return playerLoading;
    }

    // Draws the orb in box. The box stays hidden until it has drawn, so a load that fails
    // leaves nothing behind (and "Thinking" keeps its three dots).
    function orb(box, path) {
        var still = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
        var animation = null;
        var playing = true;
        var destroyed = false;

        loadPlayer().then(function (lottie) {
            if (destroyed) return;
            animation = lottie.loadAnimation({
                container: box,
                renderer: 'svg',
                loop: true,
                autoplay: false,
                path: path,
                rendererSettings: { viewBoxSize: ORB_VIEWBOX }
            });
            animation.addEventListener('DOMLoaded', function () {
                box.classList.add('is-ready');
                if (still) animation.goToAndStop(ORB_STILL_FRAME, true);
                else if (playing) animation.play();
            });
        }).catch(function () { /* no orb */ });

        return {
            setPlaying: function (on) {
                playing = on;
                if (!animation || still) return;
                if (on) animation.play(); else animation.pause();
            },
            destroy: function () {
                destroyed = true;
                if (animation) animation.destroy();
                animation = null;
            }
        };
    }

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
        var cardCount = 0;    // for unique input ids
        var chat = [];        // [{ role: 'user' | 'assistant', text }], whole exchanges, oldest first
        var welcomeOrb = null;

        // ---- Open, close, wide ----------------------------------------------

        // The welcome orb only moves while it can be seen.
        function syncOrb() {
            if (welcomeOrb) welcomeOrb.setPlaying(pane.classList.contains('is-open') && !welcome.hidden);
        }

        function open() {
            pane.classList.add('is-open');
            document.body.classList.add('assistant-open');
            launcher.setAttribute('aria-expanded', 'true');
            launcher.hidden = true;
            if (!welcomeOrb) welcomeOrb = orb(document.getElementById('plAssistantOrb'), text.orb);
            syncOrb();
            input.focus();
        }

        function close() {
            stopListening(true);
            pane.classList.remove('is-open');
            document.body.classList.remove('assistant-open');
            launcher.setAttribute('aria-expanded', 'false');
            launcher.hidden = false;
            syncOrb();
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
            syncOrb();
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
            meta.appendChild(document.createTextNode(text.name));
            li.appendChild(meta);
            var content = document.createElement('div');
            content.className = 'assistant-msg-content';
            li.appendChild(content);
            list.appendChild(li);
            scrollToEnd();
            return content;
        }

        // The orb, with three dots until it has drawn. The caller destroys what is returned.
        function showThinking(content) {
            content.textContent = '';
            var thinking = document.createElement('span');
            thinking.className = 'assistant-thinking';
            thinking.setAttribute('role', 'status');
            thinking.setAttribute('aria-label', text.thinking);
            var box = document.createElement('span');
            box.className = 'assistant-orb';
            box.setAttribute('aria-hidden', 'true');
            var dots = document.createElement('span');
            dots.className = 'assistant-typing';
            for (var i = 0; i < 3; i++) dots.appendChild(document.createElement('span'));
            thinking.appendChild(box);
            thinking.appendChild(dots);
            content.appendChild(thinking);
            return orb(box, text.orb);
        }

        // ---- Proposal cards ---------------------------------------------------

        function status(card, message, kind) {
            var p = card.querySelector('.assistant-card-status');
            if (!p) {
                p = document.createElement('p');
                p.className = 'assistant-card-status';
                p.setAttribute('role', 'status');
                card.appendChild(p);
            }
            p.className = 'assistant-card-status' + (kind ? ' is-' + kind : '');
            p.textContent = message;
            return p;
        }

        // Exercise, patient, the numbers (editable), Confirm and Cancel.
        function assignmentCard(proposal) {
            var card = document.createElement('form');
            card.className = 'assistant-card';

            var title = document.createElement('p');
            title.className = 'assistant-card-title';
            title.dir = 'auto';
            title.textContent = proposal.exerciseName;
            card.appendChild(title);

            var sub = document.createElement('p');
            sub.className = 'assistant-card-sub';
            sub.dir = 'auto';
            sub.textContent = text.assignTo.replace('{0}', function () { return proposal.patientName; });
            card.appendChild(sub);

            var fields = document.createElement('fieldset');
            fields.className = 'assistant-card-fields';
            var inputs = {};
            ASSIGN_FIELDS.forEach(function (f, i) {
                var wrap = document.createElement('div');
                var id = 'plAssistantCard' + (++cardCount) + '-' + i;
                var label = document.createElement('label');
                label.htmlFor = id;
                label.textContent = text[f.label];
                var input = document.createElement('input');
                input.type = 'number';
                input.id = id;
                input.className = 'form-input';
                input.inputMode = 'numeric';
                input.required = true;
                input.min = f.min;
                input.max = f.max;
                input.step = 1;
                input.value = proposal[f.key];
                inputs[f.key] = input;
                wrap.appendChild(label);
                wrap.appendChild(input);
                fields.appendChild(wrap);
            });
            card.appendChild(fields);

            var actions = document.createElement('div');
            actions.className = 'assistant-card-actions';
            var cancel = document.createElement('button');
            cancel.type = 'button';
            cancel.className = 'btn btn-ghost';
            cancel.textContent = text.cancel;
            var confirm = document.createElement('button');
            confirm.type = 'submit';
            confirm.className = 'btn btn-primary';
            confirm.textContent = text.confirm;
            actions.appendChild(cancel);
            actions.appendChild(confirm);
            card.appendChild(actions);

            function finish(message, kind) {
                fields.disabled = true;
                actions.remove();
                return status(card, message, kind);
            }

            cancel.addEventListener('click', function () {
                finish(text.cancelled);
            });

            card.addEventListener('submit', async function (e) {
                e.preventDefault();
                if (!card.reportValidity()) return;
                confirm.disabled = true;
                cancel.disabled = true;
                fields.disabled = true;
                status(card, text.assigning);
                var body = {
                    patientId: proposal.patientId,
                    exerciseId: proposal.exerciseId,
                    therapistName: proposal.therapistName,
                    frequencyPerDay: proposal.frequencyPerDay
                };
                ASSIGN_FIELDS.forEach(function (f) { body[f.key] = parseInt(inputs[f.key].value, 10); });
                try {
                    var res = await fetch(text.assignUrl, {
                        method: 'POST',
                        headers: {
                            'Content-Type': 'application/json',
                            'Accept': 'application/json',
                            'RequestVerificationToken': token
                        },
                        body: JSON.stringify(body)
                    });
                    if (res.status === 401) { window.location.reload(); return; }
                    var data = await res.json().catch(function () { return null; });
                    if (!res.ok) throw new Error((data && data.message) || text.assignError);
                    var done = finish(text.assigned, 'done');
                    if (data && data.patientUrl) {
                        var link = document.createElement('a');
                        link.href = data.patientUrl;
                        link.textContent = text.openPatient;
                        done.appendChild(link);
                    }
                } catch (err) {
                    // Still a card: the user can fix the numbers or try again.
                    confirm.disabled = false;
                    cancel.disabled = false;
                    fields.disabled = false;
                    status(card, err.message && err.name === 'Error' ? err.message : text.assignError, 'error');
                }
            });

            return card;
        }

        // ---- Request cards ----------------------------------------------------

        // Clinic time, like the rest of the panel ("Wed, Nov 11, 14:00"), with Western digits.
        var locale = document.documentElement.lang === 'ar' ? 'ar-u-nu-latn' : 'en-US';
        var timeFormat = new Intl.DateTimeFormat(
            locale,
            { timeZone: text.timeZone, weekday: 'short', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });

        function when(iso) {
            var d = new Date(iso);
            return isNaN(d.getTime()) ? '' : timeFormat.format(d);
        }

        function isolate(value) {
            var bdi = document.createElement('bdi');
            bdi.textContent = value;
            return bdi;
        }

        function postJson(url, body) {
            return fetch(url, {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'Accept': 'application/json',
                    'RequestVerificationToken': token
                },
                body: JSON.stringify(body)
            });
        }

        // A pending request: who, when, with whom. With a decision (Sina prepared one
        // action for a request the user named) the card offers that action and Cancel; in
        // the queue it offers Reject and Accept. Either way the tap posts to
        // AssistantController.Decide, the same API calls as the Requests page.
        function requestCard(req, decision) {
            var card = document.createElement('div');
            card.className = 'assistant-card assistant-request';

            var row = document.createElement('div');
            row.className = 'assistant-request-row';
            var info = document.createElement('div');
            info.className = 'assistant-request-info';
            // Names in <bdi>: an Arabic name keeps its own direction without pulling the
            // line to the other side of the card.
            var title = document.createElement('p');
            title.className = 'assistant-card-title';
            title.appendChild(isolate(req.patientName));
            info.appendChild(title);
            var sub = document.createElement('p');
            sub.className = 'assistant-card-sub';
            sub.appendChild(document.createTextNode(when(req.scheduledAt) + ' · '));
            sub.appendChild(isolate(req.therapistName));
            info.appendChild(sub);
            if (req.rescheduleFrom) {
                var from = document.createElement('p');
                from.className = 'assistant-card-sub';
                from.textContent = text.rescheduleFrom.replace('{0}', function () { return when(req.rescheduleFrom); });
                info.appendChild(from);
            }
            row.appendChild(info);

            var actions = document.createElement('div');
            actions.className = 'assistant-card-actions';
            function button(label, cls, choice) {
                var b = document.createElement('button');
                b.type = 'button';
                b.className = 'btn btn-sm ' + cls;
                b.textContent = label;
                if (choice) b.addEventListener('click', function () { decide(choice); });
                actions.appendChild(b);
                return b;
            }
            var accept = text.accept, reject = text.reject;
            if (decision) {
                button(text.cancel, 'btn-ghost').addEventListener('click', function () {
                    actions.remove();
                    status(card, text.cancelled);
                });
                if (decision === 'accept') button(accept, 'btn-primary', 'accept');
                else button(reject, 'btn-danger', 'decline');
            } else {
                button(reject, 'btn-danger-outline', 'decline');
                button(accept, 'btn-primary', 'accept');
            }
            row.appendChild(actions);
            card.appendChild(row);

            function setBusy(busy) {
                actions.querySelectorAll('button').forEach(function (b) { b.disabled = busy; });
            }

            async function decide(choice) {
                // In the queue Reject sits next to Accept: ask first, as the Requests page does.
                // A card Sina prepared for "decline …" is already that question.
                if (choice === 'decline' && !decision && !window.confirm(text.rejectConfirm)) return;
                setBusy(true);
                status(card, text.saving);
                try {
                    var res = await postJson(text.decideUrl, { appointmentId: req.appointmentId, decision: choice });
                    if (res.status === 401) { window.location.reload(); return; }
                    var data = await res.json().catch(function () { return null; });
                    if (res.status === 409) {
                        // Someone else decided it, or it expired: say so and let it drop out.
                        actions.remove();
                        card.classList.add('is-gone');
                        status(card, (data && data.message) || text.decideError);
                        return;
                    }
                    if (!res.ok) throw new Error((data && data.message) || text.decideError);
                    actions.remove();
                    status(card, choice === 'accept' ? text.accepted : text.rejected, 'done');
                } catch (err) {
                    setBusy(false);
                    status(card, err.message && err.name === 'Error' ? err.message : text.decideError, 'error');
                }
            }

            return card;
        }

        // The queue: up to five request cards, "Show 5 more" (AssistantController.MoreRequests,
        // the same filter, no model call) and a link to the Requests page. Requests that
        // already have their own card in this answer are left out.
        function requestQueue(proposal, skip) {
            var group = document.createElement('div');
            group.className = 'assistant-requests';
            var cards = document.createElement('div');
            group.appendChild(cards);
            var shown = [];

            function add(requests) {
                (requests || []).forEach(function (req) {
                    shown.push(req.appointmentId);
                    if (!skip[req.appointmentId]) cards.appendChild(requestCard(req));
                });
            }
            add(proposal.requests);

            var footer = document.createElement('div');
            footer.className = 'assistant-requests-footer';
            var more = document.createElement('button');
            more.type = 'button';
            more.className = 'btn btn-ghost btn-sm';
            var error = document.createElement('p');
            error.className = 'assistant-card-status is-error';
            error.setAttribute('role', 'status');
            error.hidden = true;
            var link = document.createElement('a');
            link.href = text.requestsUrl;
            link.textContent = text.openRequests;

            function syncMore(remaining) {
                more.hidden = !(remaining > 0);
                more.textContent = text.showMore.replace('{0}', String(Math.min(PAGE_SIZE, remaining)));
            }
            syncMore(proposal.remaining);

            more.addEventListener('click', async function () {
                more.disabled = true;
                error.hidden = true;
                try {
                    var res = await postJson(text.moreRequestsUrl, {
                        shown: shown, day: proposal.day || null, therapistIds: proposal.therapistIds || null
                    });
                    if (res.status === 401) { window.location.reload(); return; }
                    var data = await res.json().catch(function () { return null; });
                    if (!res.ok || !data) throw new Error((data && data.message) || text.moreError);
                    add(data.requests);
                    syncMore(data.remaining);
                } catch (err) {
                    error.textContent = err.message && err.name === 'Error' ? err.message : text.moreError;
                    error.hidden = false;
                } finally {
                    more.disabled = false;
                }
            });

            footer.appendChild(more);
            footer.appendChild(link);
            group.appendChild(footer);
            group.appendChild(error);
            return group;
        }

        // ---- Openings cards ---------------------------------------------------

        // The card's day is a clinic calendar date: format it as that date, not as an instant.
        var dayFormat = new Intl.DateTimeFormat(locale, { timeZone: 'UTC', weekday: 'long', month: 'short', day: 'numeric' });

        function dayLabel(day) {
            var d = new Date(day + 'T12:00:00Z');
            return isNaN(d.getTime()) ? day : dayFormat.format(d);
        }

        function hourLabel(hour) {
            return (hour < 10 ? '0' : '') + hour + ':00';
        }

        // One day of one therapist's schedule: the hours as chips (all ticked; untick any to
        // leave it out), Cancel and Confirm. Confirm posts to AssistantController.Openings,
        // which makes the schedule page's calls hour by hour.
        function openingsCard(proposal) {
            var opening = proposal.action === 'open';
            var card = document.createElement('form');
            card.className = 'assistant-card';

            var title = document.createElement('p');
            title.className = 'assistant-card-title';
            title.textContent = (opening ? text.openDay : text.closeDay)
                .replace('{0}', function () { return dayLabel(proposal.day); });
            card.appendChild(title);
            var sub = document.createElement('p');
            sub.className = 'assistant-card-sub';
            sub.appendChild(isolate(proposal.therapistName));
            card.appendChild(sub);

            var fields = document.createElement('fieldset');
            fields.className = 'assistant-card-hours cn-chips';
            var legend = document.createElement('legend');
            legend.className = 'visually-hidden';
            legend.textContent = text.hours;
            fields.appendChild(legend);
            var boxes = (proposal.hours || []).map(function (h) {
                var chip = document.createElement('label');
                chip.className = 'cn-chip';
                var box = document.createElement('input');
                box.type = 'checkbox';
                box.checked = true;
                box.value = h.scheduledAt;
                var span = document.createElement('span');
                span.textContent = hourLabel(h.hour);
                chip.appendChild(box);
                chip.appendChild(span);
                fields.appendChild(chip);
                return { box: box, hour: h.hour, at: new Date(h.scheduledAt).getTime() };
            });
            card.appendChild(fields);

            var actions = document.createElement('div');
            actions.className = 'assistant-card-actions';
            var cancel = document.createElement('button');
            cancel.type = 'button';
            cancel.className = 'btn btn-ghost';
            cancel.textContent = text.cancel;
            var confirm = document.createElement('button');
            confirm.type = 'submit';
            confirm.className = 'btn btn-primary';
            confirm.textContent = text.confirm;
            actions.appendChild(cancel);
            actions.appendChild(confirm);
            card.appendChild(actions);

            // Hours already done stay ticked but can't be sent again.
            function setBusy(busy) {
                confirm.disabled = busy;
                cancel.disabled = busy;
                boxes.forEach(function (b) { if (!b.done) b.box.disabled = busy; });
            }

            cancel.addEventListener('click', function () {
                boxes.forEach(function (b) { b.box.disabled = true; });
                actions.remove();
                status(card, text.cancelled);
            });

            card.addEventListener('submit', async function (e) {
                e.preventDefault();
                var chosen = boxes.filter(function (b) { return b.box.checked && !b.done; });
                if (!chosen.length) { status(card, text.pickHour, 'error'); return; }
                setBusy(true);
                status(card, text.saving);
                try {
                    var res = await postJson(text.openingsUrl, {
                        therapistId: proposal.therapistId,
                        action: proposal.action,
                        slots: chosen.map(function (b) { return b.box.value; })
                    });
                    if (res.status === 401) { window.location.reload(); return; }
                    var data = await res.json().catch(function () { return null; });
                    if (!res.ok || !data) throw new Error((data && data.message) || text.scheduleError);

                    var done = (data.done || []).map(function (iso) { return new Date(iso).getTime(); });
                    chosen.forEach(function (b) { if (done.indexOf(b.at) >= 0) b.done = true; });
                    var failed = chosen.filter(function (b) { return !b.done; });
                    if (failed.length) {
                        // The rest are done; these can be tried again.
                        setBusy(false);
                        boxes.forEach(function (b) { if (b.done) b.box.disabled = true; });
                        status(card, text.hoursFailed.replace('{0}', failed.map(function (b) { return hourLabel(b.hour); }).join(', ')), 'error');
                        return;
                    }
                    boxes.forEach(function (b) { b.box.disabled = true; });
                    actions.remove();
                    var p = status(card, opening ? text.hoursOpened : text.hoursClosed, 'done');
                    if (data.scheduleUrl) {
                        var link = document.createElement('a');
                        link.href = data.scheduleUrl;
                        link.textContent = text.openSchedule;
                        p.appendChild(link);
                    }
                } catch (err) {
                    setBusy(false);
                    status(card, err.message && err.name === 'Error' ? err.message : text.scheduleError, 'error');
                }
            });

            return card;
        }

        // A template with {0}, {1}... as nodes, each value isolated (names can be Arabic).
        function fill(template, values) {
            var frag = document.createDocumentFragment();
            template.split(/(\{\d\})/).forEach(function (part) {
                var m = /^\{(\d)\}$/.exec(part);
                if (m) frag.appendChild(isolate(values[+m[1]] || ''));
                else if (part) frag.appendChild(document.createTextNode(part));
            });
            return frag;
        }

        // One appointment in one open slot: when, who, the visit type, Cancel and Confirm.
        // Confirm posts to AssistantController.Book, the New Appointment modal's call.
        function appointmentCard(proposal) {
            var card = document.createElement('form');
            card.className = 'assistant-card';

            var title = document.createElement('p');
            title.className = 'assistant-card-title';
            title.textContent = text.bookAt.replace('{0}', function () { return when(proposal.scheduledAt); });
            card.appendChild(title);
            var sub = document.createElement('p');
            sub.className = 'assistant-card-sub';
            sub.appendChild(fill(text.bookWith, [proposal.patientName, proposal.therapistName]));
            card.appendChild(sub);
            var visit = document.createElement('p');
            visit.className = 'assistant-card-sub';
            visit.appendChild(isolate(proposal.title));
            card.appendChild(visit);

            var actions = document.createElement('div');
            actions.className = 'assistant-card-actions';
            var cancel = document.createElement('button');
            cancel.type = 'button';
            cancel.className = 'btn btn-ghost';
            cancel.textContent = text.cancel;
            var confirm = document.createElement('button');
            confirm.type = 'submit';
            confirm.className = 'btn btn-primary';
            confirm.textContent = text.confirm;
            actions.appendChild(cancel);
            actions.appendChild(confirm);
            card.appendChild(actions);

            cancel.addEventListener('click', function () {
                actions.remove();
                status(card, text.cancelled);
            });

            card.addEventListener('submit', async function (e) {
                e.preventDefault();
                confirm.disabled = true;
                cancel.disabled = true;
                status(card, text.booking);
                try {
                    var res = await postJson(text.bookUrl, {
                        patientId: proposal.patientId,
                        slotId: proposal.slotId,
                        scheduledAt: proposal.scheduledAt,
                        title: proposal.title
                    });
                    if (res.status === 401) { window.location.reload(); return; }
                    var data = await res.json().catch(function () { return null; });
                    if (res.status === 409) {
                        // Taken meanwhile: nothing to retry on this card.
                        actions.remove();
                        card.classList.add('is-gone');
                        status(card, (data && data.message) || text.bookError, 'error');
                        return;
                    }
                    if (!res.ok) throw new Error((data && data.message) || text.bookError);
                    actions.remove();
                    var p = status(card, text.booked, 'done');
                    if (data && data.appointmentsUrl) {
                        var link = document.createElement('a');
                        link.href = data.appointmentsUrl;
                        link.textContent = text.openAppointments;
                        p.appendChild(link);
                    }
                } catch (err) {
                    confirm.disabled = false;
                    cancel.disabled = false;
                    status(card, err.message && err.name === 'Error' ? err.message : text.bookError, 'error');
                }
            });

            return card;
        }

        function showProposals(content, proposals) {
            proposals = (proposals || []).filter(Boolean);
            var own = {};
            proposals.forEach(function (p) {
                if (p.kind === 'requestDecision' && p.request) own[p.request.appointmentId] = true;
            });
            proposals.forEach(function (proposal) {
                if (proposal.kind === 'assignment') content.appendChild(assignmentCard(proposal));
                else if (proposal.kind === 'requestDecision' && proposal.request)
                    content.appendChild(requestCard(proposal.request, proposal.decision));
                else if (proposal.kind === 'requestQueue') content.appendChild(requestQueue(proposal, own));
                else if (proposal.kind === 'openings') content.appendChild(openingsCard(proposal));
                else if (proposal.kind === 'appointment') content.appendChild(appointmentCard(proposal));
            });
        }

        function showAnswer(content, answer, proposals) {
            content.textContent = '';
            var prose = document.createElement('div');
            prose.className = 'assistant-answer';
            prose.dir = 'auto';
            renderAnswer(prose, answer);
            content.appendChild(prose);
            showProposals(content, proposals);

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
            var thinking = showThinking(content);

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
                    body: JSON.stringify({ message: question, history: chat.slice() }),
                    signal: controller.signal
                });
                // The session ended: reloading takes them to the picker or the login page.
                if (res.status === 401) { window.location.reload(); return; }
                var data = await res.json().catch(function () { return null; });
                if (!res.ok || !data) {
                    showError(content, (data && data.message) || text.error, question);
                } else {
                    showAnswer(content, data.text || '', data.proposals);
                    remember(question, data.historyText || data.text || '');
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
                thinking.destroy();
                if (pending && pending.controller === controller) pending = null;
                syncSend();
                scrollToEnd();
            }
        }

        // Keeps an answered question for the next one. Unanswered ones (an error, Stop) are
        // left out, so the chat stays whole exchanges.
        function remember(question, answer) {
            if (!answer.trim()) return;
            chat.push({ role: 'user', text: question }, { role: 'assistant', text: answer.slice(0, MAX_HISTORY_TEXT) });
            function total() { return chat.reduce(function (n, t) { return n + t.text.length; }, 0); }
            while (chat.length > MAX_HISTORY_TURNS || total() > MAX_HISTORY_TOTAL) chat.splice(0, 2);
        }

        function stop() {
            if (pending) pending.controller.abort();
        }

        function reset() {
            stop();
            stopListening(true);
            setVoiceStatus('');
            pending = null;
            chat = [];
            list.replaceChildren();
            welcome.hidden = false;
            syncOrb();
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

        // ---- Voice -----------------------------------------------------------
        // The browser's own speech recognition (Google in Chrome and Edge, Apple in
        // Safari) turns speech into text in the box; nothing is sent until Send. Where
        // the browser has none (Firefox) the buttons stay hidden.

        var Recognition = window.SpeechRecognition || window.webkitSpeechRecognition;
        var mic = document.getElementById('plAssistantMic');
        var voiceLang = document.getElementById('plAssistantVoiceLang');
        var voiceStatus = document.getElementById('plAssistantVoiceStatus');
        var placeholder = input.placeholder;
        var listening = null;   // the SpeechRecognition while it listens
        var lang = (document.documentElement.lang || '').toLowerCase().indexOf('ar') === 0 ? 'ar' : 'en';
        try { var saved = localStorage.getItem(VOICE_LANG_KEY); if (saved === 'ar' || saved === 'en') lang = saved; } catch (e) { /* private mode */ }

        var VOICE_ERRORS = {
            'not-allowed': 'voiceDenied',
            'service-not-allowed': 'voiceDenied',
            'no-speech': 'voiceSilent',
            'audio-capture': 'voiceNoMic',
            'network': 'voiceOffline',
            'language-not-supported': 'voiceLanguage'
        };

        function setVoiceStatus(message) {
            voiceStatus.textContent = message || '';
            voiceStatus.hidden = !message;
        }

        function syncVoice() {
            var on = !!listening;
            mic.classList.toggle('is-listening', on);
            mic.setAttribute('aria-pressed', on ? 'true' : 'false');
            mic.setAttribute('aria-label', on ? text.stopListening : text.listen);
            mic.title = on ? text.stopListening : text.listen;
            input.placeholder = on ? text.listening : placeholder;
            voiceLang.textContent = lang === 'ar' ? 'AR' : 'EN';
            voiceLang.setAttribute('aria-label', lang === 'ar' ? text.voiceAr : text.voiceEn);
            voiceLang.title = voiceLang.getAttribute('aria-label');
            voiceLang.disabled = on;
        }

        // What was said goes after what is already in the box.
        function putInBox(before, said) {
            said = said.replace(/\s+/g, ' ').trim();
            input.value = (before && said ? before + ' ' + said : before + said).slice(0, input.maxLength);
            fitInput();
            syncSend();
            input.scrollTop = input.scrollHeight;
        }

        function listen(locales) {
            var recognition = new Recognition();
            recognition.lang = locales[0];
            recognition.continuous = true;
            recognition.interimResults = true;
            recognition.maxAlternatives = 1;

            var before = input.value.trim();
            var heard = '';
            var retrying = false;

            recognition.onresult = function (e) {
                if (listening !== recognition) return;   // dropped by Send, New chat or close
                var guess = '';
                for (var i = e.resultIndex; i < e.results.length; i++) {
                    var said = e.results[i][0].transcript;
                    if (e.results[i].isFinal) heard += ' ' + said; else guess += ' ' + said;
                }
                putInBox(before, heard + guess);
            };
            recognition.onerror = function (e) {
                if (e.error === 'language-not-supported' && locales.length > 1) {
                    retrying = true;
                    return;
                }
                if (e.error !== 'aborted') setVoiceStatus(text[VOICE_ERRORS[e.error] || 'voiceError']);
            };
            recognition.onend = function () {
                if (listening !== recognition) return;
                listening = null;
                if (retrying) { listen(locales.slice(1)); return; }
                putInBox(before, heard);   // drops a guess that never became final
                syncVoice();
                input.focus();
            };

            listening = recognition;
            setVoiceStatus('');
            syncVoice();
            try {
                recognition.start();
            } catch (e) {
                listening = null;
                syncVoice();
                setVoiceStatus(text.voiceError);
            }
        }

        // Stop keeps what was heard; abort (Send, New chat, close) drops the rest.
        function stopListening(drop) {
            if (!listening) return;
            var recognition = listening;
            if (drop) {
                listening = null;
                recognition.abort();
                input.placeholder = placeholder;
                syncVoice();
            } else {
                recognition.stop();
            }
        }

        if (Recognition) {
            mic.hidden = false;
            voiceLang.hidden = false;
            syncVoice();
            mic.addEventListener('click', function () {
                if (listening) stopListening(false); else listen(VOICE_LOCALES[lang]);
            });
            voiceLang.addEventListener('click', function () {
                lang = lang === 'ar' ? 'en' : 'ar';
                try { localStorage.setItem(VOICE_LANG_KEY, lang); } catch (e) { /* private mode */ }
                syncVoice();
            });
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
            stopListening(true);
            setVoiceStatus('');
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
            if (!listening) setVoiceStatus('');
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
