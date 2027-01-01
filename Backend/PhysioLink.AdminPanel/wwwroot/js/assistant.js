// The assistant pane (Views/Shared/_AssistantPanel.cshtml). Each question goes to
// AssistantController.Send, which forwards it to the API as the unlocked profile.
// The model's words are not trusted: answers are built from DOM nodes and text, never
// innerHTML. Only a little formatting is understood (paragraphs, lists, **bold**).
// The conversation is not stored anywhere: it names patients, and devices are shared. The
// last few questions and answers live in this page only (chat below) and go back with each
// new question, so follow-ups work; New chat or leaving the page forgets them.
// A reply can carry proposals: cards Sina prepared. Nothing is saved until the user
// presses a card's button or says "confirm" (see Voice), which posts to AssistantController.Assign (the same API call as
// the patient page's assign form), AssistantController.Decide (the same calls as the
// Requests page's Accept and Reject) or AssistantController.Openings (the schedule grid's).
(function () {
    'use strict';

    var WIDE_KEY = 'plAssistantWide';
    var VOICE_LANG_KEY = 'plAssistantVoiceLang';
    var SPEAKER_KEY = 'plAssistantSpeaker';
    var SPEECH_WAIT = 10000;   // ms to wait for Sina's voice before going on without it
    var MAX_SPOKEN = 1500;     // as the API's SpeechText

    // The browser's own voices good enough for Sina, best first: women, natural-sounding,
    // and careful with what they are given, because answers name patients. Edge's "Online
    // (Natural)" voices are made by Microsoft, which deletes the text after converting it;
    // Apple's speak on the device. Chrome's own voices go to Google and are left out, and so
    // are the old robotic Windows ones. Edge lists the Arabic voices by their Arabic names.
    var BROWSER_VOICES = {
        ar: [
            { lang: 'ar-JO', names: ['سناء', 'Sana'] },
            { lang: 'ar-LB', names: ['ليلى', 'Layla'] },
            { lang: 'ar-SY', names: ['أماني', 'Amany'] },
            { lang: 'ar-EG', names: ['سلمى', 'Salma'] },
            { lang: 'ar-SA', names: ['زارية', 'Zariyah'] },
            { apple: true, lang: 'ar', names: ['Laila', 'Mariam', 'ليلى', 'مريم'] }
        ],
        en: [
            { lang: 'en-US', names: ['Ava', 'Emma', 'Jenny', 'Aria'] },
            { lang: 'en-GB', names: ['Sonia', 'Libby'] },
            { apple: true, lang: 'en-US', names: ['Ava', 'Zoe', 'Allison', 'Samantha'] },
            { apple: true, lang: 'en-GB', names: ['Serena', 'Kate'] }
        ]
    };

    function pickVoice(voices, language) {
        var found = null;
        BROWSER_VOICES[language].some(function (want) {
            return want.names.some(function (name) {
                var matches = voices.filter(function (v) {
                    if (v.lang.replace('_', '-').indexOf(want.lang) !== 0) return false;
                    var parts = want.apple
                        ? v.localService && /^(\S+)(?: \((?:Enhanced|Premium)\))?$/.exec(v.name)
                        : /^Microsoft (\S+?) ?(?:Multilingual)? Online \(Natural\)/.exec(v.name);
                    return !!parts && parts[1] === name;
                });
                // Apple's better recordings, when they are installed.
                found = matches.find(function (v) { return /\((?:Enhanced|Premium)\)/.test(v.name); }) || matches[0] || null;
                return !!found;
            });
        });
        return found;
    }

    // The same two rules as the API's SpeechText: which voice reads an answer, and the
    // answer without its formatting. Returned as sentences, because browsers cut off long
    // ones.
    function answerLanguage(answer) {
        var arabic = (answer.match(/[\u0621-\u064A]/g) || []).length;
        return arabic && arabic >= (answer.match(/[a-z]/gi) || []).length ? 'ar' : 'en';
    }

    function spokenSentences(answer) {
        var left = MAX_SPOKEN;
        return answer.split('\n').reduce(function (all, line) {
            line = line.replace(/^\s*(?:#{1,6}|[-*•])\s+/, '').replace(/\*\*|`/g, '')
                .replace(/[\p{Extended_Pictographic}\uFE0F]/gu, '').trim();
            return all.concat(line.match(/.+?(?:[.!?؟…](?=\s|$)|$)/g) || []);
        }, []).map(function (s) { return s.trim(); }).filter(function (s) {
            left -= s.length;
            return /[\p{L}\p{N}]/u.test(s) && left >= 0;
        });
    }

    // A moment of silence. Safari only lets a player start later, by itself, if it was
    // first started by a click.
    var SILENCE = 'data:audio/wav;base64,UklGRiwAAABXQVZFZm10IBAAAAABAAEAQB8AAEAfAAABAAgAZGF0YQgAAACAgICAgICAgA==';
    // One language per recording. Arabic tries the Palestinian locale first; a browser
    // that doesn't know it gets the next one.
    var VOICE_LOCALES = { ar: ['ar-PS', 'ar-JO', 'ar-SA'], en: ['en-US'] };
    var MAX_INPUT_HEIGHT = 160;

    // Answering a card by voice. Only these words count, and only when nothing else was
    // said: "yes but at 11" is a message to Sina, not a confirm. No "ok" or "تمام": people
    // mutter those while reading. Arabic is written as normalize() leaves it.
    var CARD_WORDS = {
        confirm: ['confirm', 'confirmed', 'yes', 'نعم', 'ايوه', 'ايوا', 'تاكيد', 'اكد', 'اكدي', 'اكده', 'اكدها', 'اكيد', 'موافق', 'موافقه', 'كونفيرم', 'كنفرم'],
        accept: ['accept', 'قبول', 'اقبل', 'اقبلي', 'اقبله'],
        reject: ['reject', 'decline', 'رفض', 'ارفض', 'ارفضي', 'ارفضه'],
        cancel: ['cancel', 'cancelled', 'canceled', 'no', 'لا', 'الغاء', 'الغ', 'الغي', 'الغيه', 'الغيها', 'كنسل'],
        all: ['all', 'everything', 'الكل', 'كلهم', 'كلها', 'كله', 'الجميع'],
        filler: ['please', 'it', 'them', 'sina', 'سينا']
    };
    var CARD_PHRASES = [['go ahead', 'confirm'], ['لو سمحت', ''], ['لو سمحتي', ''], ['من فضلك', '']];
    // The words the pane suggests, in the language the mic is listening for.
    var SAY = {
        en: { confirm: 'confirm', accept: 'accept', reject: 'reject', cancel: 'cancel', all: 'all' },
        ar: { confirm: 'تأكيد', accept: 'قبول', reject: 'رفض', cancel: 'إلغاء', all: 'الكل' }
    };
    var COMMAND_PAUSE = 900;      // ms of quiet after the word, in case the sentence goes on
    var ANSWER_WINDOW = 20000;    // ms the mic stays open by itself for an answer

    function normalize(said) {
        return said.toLowerCase()
            .replace(/[\u064B-\u0652\u0670\u0640]/g, '')
            .replace(/[أإآٱ]/g, 'ا').replace(/ى/g, 'ي').replace(/ة/g, 'ه')
            .replace(/[^a-z0-9\u0621-\u064A]+/g, ' ')
            .trim();
    }

    // { kind: 'confirm' | 'accept' | 'reject' | 'cancel', all } or null when it is anything else.
    function cardCommand(said) {
        var words = ' ' + normalize(said) + ' ';
        CARD_PHRASES.forEach(function (p) { words = words.split(' ' + p[0] + ' ').join(' ' + p[1] + ' '); });
        var kind = null, all = false;
        var known = words.split(' ').filter(Boolean).every(function (word) {
            var is = Object.keys(CARD_WORDS).find(function (k) { return CARD_WORDS[k].indexOf(word) >= 0; });
            if (!is) return false;
            if (is === 'filler') return true;
            if (is === 'all') { all = true; return true; }
            // "yes, accept" is an accept; "no, confirm" is nothing.
            if (!kind || kind === is || (kind === 'confirm' && is !== 'cancel')) { kind = is; return true; }
            return is === 'confirm' && kind !== 'cancel';
        });
        return known && kind ? { kind: kind, all: all } : null;
    }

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
    var SPEAKER_ICON = ['M11 5 6 9H2v6h4l5 4z', 'M15.5 8.5a5 5 0 0 1 0 7', 'M18.5 5.5a9 9 0 0 1 0 13'];
    var STOP_ICON = ['M7 7h10v10H7z'];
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
        var speaker = document.getElementById('plAssistantSpeaker');
        // Her voice: the API's when it has one (a speak URL). Without it, or when it fails (its
        // free characters are used up, say), the browser's own.
        var player = text.speakUrl ? new Audio() : null;
        var synth = window.speechSynthesis && window.SpeechSynthesisUtterance ? window.speechSynthesis : null;
        var playerUnlocked = false;
        var speakerOn = true;
        var answers = new WeakMap();   // Read aloud button -> its answer
        var speaking = null;  // { controller, button, end } while Sina speaks (or is about to)
        try { if (localStorage.getItem(SPEAKER_KEY) === '0') speakerOn = false; } catch (e) { /* private mode */ }
        var offers = [];      // the last answer's cards that a word can answer: { card, choice, save, cancel }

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
            stopSpeaking();
            stopListening(true);
            setVoiceStatus('');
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

        // Done: the card says so at once, and its buttons go once the pressed one has pulsed.
        function settle(actions, button) {
            window.plConfirm.pulse(button).then(function () { actions.remove(); });
        }

        // Confirm and Cancel, by button or by voice: the same two functions either way.
        function answerable(card, cancelButton, save, drop) {
            cancelButton.addEventListener('click', drop);
            card.addEventListener('submit', function (e) {
                e.preventDefault();
                save();
            });
            offers.push({ card: card, choice: 'confirm', save: save, cancel: drop });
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

            function drop() {
                fields.disabled = true;
                actions.remove();
                status(card, text.cancelled);
            }

            async function save() {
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
                    settle(actions, confirm);
                    var done = status(card, text.assigned, 'done');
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
            }

            answerable(card, cancel, save, drop);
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
            var acceptButton = null;
            if (decision) {
                var drop = function () {
                    actions.remove();
                    status(card, text.cancelled);
                };
                button(text.cancel, 'btn-ghost').addEventListener('click', drop);
                offers.push({
                    card: card,
                    choice: decision === 'accept' ? 'accept' : 'reject',
                    save: function () { return decide(decision === 'accept' ? 'accept' : 'decline'); },
                    cancel: drop
                });
                if (decision === 'accept') acceptButton = button(accept, 'btn-primary', 'accept');
                else button(reject, 'btn-danger', 'decline');
            } else {
                button(reject, 'btn-danger-outline', 'decline');
                acceptButton = button(accept, 'btn-primary', 'accept');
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
                    if (choice === 'accept') settle(actions, acceptButton);
                    else actions.remove();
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

            function drop() {
                boxes.forEach(function (b) { b.box.disabled = true; });
                actions.remove();
                status(card, text.cancelled);
            }

            async function save() {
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
                    settle(actions, confirm);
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
            }

            answerable(card, cancel, save, drop);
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

            function drop() {
                actions.remove();
                status(card, text.cancelled);
            }

            async function save() {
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
                    settle(actions, confirm);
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
            }

            answerable(card, cancel, save, drop);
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
            copy.className = 'icon-btn assistant-copy icon-swap';
            copy.setAttribute('aria-label', text.copy);
            copy.title = text.copy;
            copy.append(svg(COPY_ICON), svg(CHECK_ICON));
            copy.addEventListener('click', function () {
                if (!navigator.clipboard) return;
                navigator.clipboard.writeText(answer).then(function () {
                    copy.classList.add('is-on');
                    copy.setAttribute('aria-label', text.copied);
                    copy.title = text.copied;
                    setTimeout(function () {
                        copy.classList.remove('is-on');
                        copy.setAttribute('aria-label', text.copy);
                        copy.title = text.copy;
                    }, 1500);
                });
            });
            actions.appendChild(copy);
            if ((player || synth) && answer.trim()) actions.appendChild(readButton(answer));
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
            send.classList.toggle('is-on', busy);
            send.setAttribute('aria-label', busy ? text.stop : text.send);
            send.title = busy ? text.stop : text.send;
            send.disabled = !busy && !input.value.trim();
            list.setAttribute('aria-busy', busy ? 'true' : 'false');
        }

        // byVoice: the question was spoken, so its cards can be answered without a click.
        async function ask(question, showQuestion, byVoice) {
            if (pending) return;
            stopSpeaking();
            offers = [];
            var answer = '';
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
                    answer = data.text || '';
                    showAnswer(content, answer, data.proposals);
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
            if (!byVoice) return;
            // She finishes first: the mic would hear her. Interrupted, it stays closed.
            var speak = answer.trim() && speakerOn && canSpeak(answer) && pane.classList.contains('is-open');
            if (!speak || await say(answer)) listenForAnswer();
        }

        // ---- Sina's voice ------------------------------------------------------
        // AssistantController.Speak turns an answer into MP3; without it, or when it fails, the browser speaks,
        // where it has one of BROWSER_VOICES. Spoken questions are answered aloud unless the
        // speaker in the header is off (remembered on the device); any answer can be played
        // with its own button. Answers name patients, so typed questions stay silent. No
        // voice for a language: no buttons for it.

        function browserVoice(language) {
            return synth ? pickVoice(synth.getVoices(), language) : null;
        }

        function canSpeak(answer) {
            return !!player || !!browserVoice(answerLanguage(answer));
        }

        // Browsers load their voices late, and Edge's online ones later still.
        function syncVoices() {
            if (speaker) speaker.hidden = !(player || browserVoice('ar') || browserVoice('en'));
            list.querySelectorAll('.assistant-read').forEach(function (b) {
                b.hidden = !canSpeak(answers.get(b) || '');
            });
        }

        function readButton(answer) {
            var b = document.createElement('button');
            b.type = 'button';
            b.className = 'icon-btn assistant-copy assistant-read icon-swap';
            b.append(svg(SPEAKER_ICON), svg(STOP_ICON));
            b.addEventListener('click', function () {
                if (speaking && speaking.button === b) { stopSpeaking(); return; }
                stopListening(true);
                setVoiceStatus('');
                unlockPlayer();
                say(answer, b);
            });
            answers.set(b, answer);
            b.hidden = !canSpeak(answer);
            syncReadButton(b, false);
            return b;
        }

        function syncReadButton(b, on) {
            if (!b) return;
            b.classList.toggle('is-on', on);
            b.setAttribute('aria-label', on ? text.stopReading : text.readAloud);
            b.title = on ? text.stopReading : text.readAloud;
        }

        function unlockPlayer() {
            if (playerUnlocked || !(player || synth)) return;
            playerUnlocked = true;
            if (synth) {
                var nothing = new SpeechSynthesisUtterance(' ');
                nothing.volume = 0;
                synth.speak(nothing);
            }
            if (!player) return;
            player.src = SILENCE;
            player.play().catch(function (e) { if (e.name === 'NotAllowedError') playerUnlocked = false; });
        }

        // Resolves when she has finished, or true at once if she couldn't speak; false when
        // she was interrupted. asked: the button pressed for it, which then hears of errors.
        async function say(answer, asked) {
            stopSpeaking();
            var button = asked || Array.from(list.querySelectorAll('.assistant-read')).pop();
            var mine = speaking = { controller: new AbortController(), button: button, end: null };
            syncReadButton(button, true);
            try {
                if (player) {
                    try { await playFromServer(mine, answer); }
                    catch (e) { if (speaking === mine) await speakInBrowser(mine, answer); }
                } else {
                    await speakInBrowser(mine, answer);
                }
                return speaking === mine;
            } catch (e) {
                if (speaking !== mine) return false;
                if (asked) setVoiceStatus(text.speakError);
                return true;
            } finally {
                syncReadButton(button, false);
                if (speaking === mine) speaking = null;
            }
        }

        async function playFromServer(mine, answer) {
            var wait = setTimeout(function () { mine.controller.abort(); }, SPEECH_WAIT);
            var url = null;
            try {
                var res = await fetch(text.speakUrl, {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token },
                    body: JSON.stringify({ text: answer.slice(0, 8000) }),
                    signal: mine.controller.signal
                });
                if (res.status === 401) window.location.reload();
                if (!res.ok) throw new Error('speech');
                url = URL.createObjectURL(await res.blob());
                clearTimeout(wait);
                if (speaking !== mine) return;
                await new Promise(function (resolve, reject) {
                    mine.end = resolve;
                    player.onended = resolve;
                    player.onerror = reject;
                    player.src = url;
                    player.play().catch(reject);
                });
            } finally {
                clearTimeout(wait);
                if (url) URL.revokeObjectURL(url);
                if (speaking === mine) player.onended = player.onerror = null;
            }
        }

        async function speakInBrowser(mine, answer) {
            var voice = browserVoice(answerLanguage(answer));
            if (!voice) throw new Error('voice');
            var sentences = spokenSentences(answer);
            for (var i = 0; i < sentences.length && speaking === mine; i++) {
                await speakSentence(mine, voice, sentences[i]);
            }
        }

        function speakSentence(mine, voice, sentence) {
            var timer = null;
            return new Promise(function (resolve, reject) {
                mine.end = resolve;
                // Kept on mine: Chromium forgets the events of one nothing refers to.
                var u = mine.utterance = new SpeechSynthesisUtterance(
                    // "SEE-na", not "SIGH-na".
                    sentence.replace(/\bSina\b/gi, 'Seena'));
                u.voice = voice;
                u.lang = voice.lang;
                u.onend = resolve;
                u.onerror = reject;
                // Some browsers never say that they finished: longer than anyone takes to say it.
                u.onstart = function () {
                    clearTimeout(timer);
                    timer = setTimeout(resolve, 5000 + sentence.length * 200);
                };
                timer = setTimeout(function () { synth.cancel(); reject(new Error('voice')); }, SPEECH_WAIT);
                synth.speak(u);
            }).finally(function () { clearTimeout(timer); });
        }

        function stopSpeaking() {
            if (!speaking) return;
            var stopped = speaking;
            speaking = null;
            if (player) {
                player.onended = player.onerror = null;
                player.pause();
            }
            if (synth) synth.cancel();
            stopped.controller.abort();
            if (stopped.end) stopped.end();
        }

        function syncSpeaker() {
            speaker.setAttribute('aria-pressed', speakerOn ? 'true' : 'false');
            speaker.setAttribute('aria-label', speakerOn ? text.sinaVoiceOn : text.sinaVoiceOff);
            speaker.title = speaker.getAttribute('aria-label');
        }

        syncVoices();
        if (synth && synth.addEventListener) synth.addEventListener('voiceschanged', syncVoices);
        // The browser would go on talking on the next page.
        window.addEventListener('pagehide', stopSpeaking);

        if (speaker) {
            syncSpeaker();
            speaker.addEventListener('click', function () {
                speakerOn = !speakerOn;
                try { localStorage.setItem(SPEAKER_KEY, speakerOn ? '1' : '0'); } catch (e) { /* private mode */ }
                if (!speakerOn) stopSpeaking();
                syncSpeaker();
            });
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
            stopSpeaking();
            stopListening(true);
            setVoiceStatus('');
            pending = null;
            chat = [];
            offers = [];
            spoken = false;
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
        // The exception is a card waiting for an answer: "confirm" or "cancel" on its own
        // answers it on the spot, and never goes to the model. After a spoken question the
        // mic opens by itself for that, for ANSWER_WINDOW.

        var Recognition = window.SpeechRecognition || window.webkitSpeechRecognition;
        var mic = document.getElementById('plAssistantMic');
        var voiceLang = document.getElementById('plAssistantVoiceLang');
        var voiceStatus = document.getElementById('plAssistantVoiceStatus');
        var placeholder = input.placeholder;
        var listening = null;   // the SpeechRecognition while it listens
        var openedItself = false;   // that recording was not started by the mic button
        var spoken = false;     // some of what is in the box was said, not typed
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

        // A prompt says what to say; anything else here is a problem, in red.
        function setVoiceStatus(message, prompt) {
            voiceStatus.textContent = message || '';
            voiceStatus.hidden = !message;
            voiceStatus.classList.toggle('is-prompt', !!prompt);
        }

        function clearPrompt() {
            if (voiceStatus.classList.contains('is-prompt')) setVoiceStatus('');
        }

        function openOffers() {
            return offers.filter(function (o) {
                return o.card.isConnected && o.card.querySelector('.assistant-card-actions button:not(:disabled)');
            });
        }

        // The open cards a command is for: "accept" only fits a card that offers Accept.
        function answeredBy(command) {
            if (!command) return [];
            return openOffers().filter(function (o) {
                return command.kind === 'confirm' || command.kind === 'cancel' || o.choice === command.kind;
            });
        }

        // {0} the word that confirms the open card, {1} the one that cancels it.
        function sayTemplate(template) {
            var open = openOffers();
            if (!open.length) return '';
            var say = SAY[lang];
            var several = open.length > 1 ? ' ' + say.all : '';
            var yes = say[several ? 'confirm' : open[0].choice] + several;
            return template.replace('{0}', yes).replace('{1}', say.cancel + several);
        }

        async function answerCards(command, byVoice) {
            var targets = answeredBy(command);
            if (targets.length > 1 && !command.all) {
                // Which one? Never guess.
                var which = sayTemplate(text.voiceSeveral);
                setVoiceStatus(which, true);
                if (byVoice) setTimeout(function () { listenForAnswer(which); }, 300);
                return;
            }
            setVoiceStatus('');
            for (var i = 0; i < targets.length; i++) {
                targets[i].card.scrollIntoView({ block: 'nearest' });
                await (command.kind === 'cancel' ? targets[i].cancel() : targets[i].save());
            }
        }

        function listenForAnswer(prompt) {
            if (!Recognition || listening || pending || document.hidden || input.value.trim()
                || !pane.classList.contains('is-open') || !openOffers().length) return;
            listen(VOICE_LOCALES[lang], Date.now() + ANSWER_WINDOW, prompt);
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
            if (said) spoken = true;
            input.value = (before && said ? before + ' ' + said : before + said).slice(0, input.maxLength);
            fitInput();
            syncSend();
            input.scrollTop = input.scrollHeight;
        }

        // until: set when the mic opened by itself; it closes again then, and problems stay
        // quiet, since nobody pressed anything.
        function listen(locales, until, prompt) {
            var recognition = new Recognition();
            recognition.lang = locales[0];
            recognition.continuous = true;
            recognition.interimResults = true;
            recognition.maxAlternatives = 1;

            var before = input.value.trim();
            var heard = '';
            var retrying = false;
            var failed = false;
            var started = Date.now();
            var pause = null;

            // True when what was said answered a card instead of being a message.
            function answered() {
                var command = before ? null : cardCommand(heard);
                if (!answeredBy(command).length) return false;
                stopListening(true);
                input.value = '';
                spoken = false;
                fitInput();
                syncSend();
                answerCards(command, true);
                return true;
            }

            recognition.onresult = function (e) {
                if (listening !== recognition) return;   // dropped by Send, New chat or close
                clearTimeout(pause);
                var guess = '';
                for (var i = e.resultIndex; i < e.results.length; i++) {
                    var said = e.results[i][0].transcript;
                    if (e.results[i].isFinal) heard += ' ' + said; else guess += ' ' + said;
                }
                putInBox(before, heard + guess);
                if (!guess.trim()) pause = setTimeout(function () {
                    if (listening === recognition) answered();
                }, COMMAND_PAUSE);
            };
            recognition.onerror = function (e) {
                if (e.error === 'language-not-supported' && locales.length > 1) {
                    retrying = true;
                    return;
                }
                if (until) {
                    failed = e.error !== 'no-speech';
                    return;
                }
                if (e.error !== 'aborted') setVoiceStatus(text[VOICE_ERRORS[e.error] || 'voiceError']);
            };
            recognition.onend = function () {
                clearTimeout(pause);
                if (listening !== recognition) return;
                listening = null;
                if (retrying) { listen(locales.slice(1), until, prompt); return; }
                // The browser gives up after a few quiet seconds: the card may still be being read.
                if (until && !heard && !failed && Date.now() < until && Date.now() - started > 1000 && openOffers().length) {
                    listen(locales, until, prompt);
                    return;
                }
                putInBox(before, heard);   // drops a guess that never became final
                syncVoice();
                if (answered()) return;
                if (until) {
                    // Not into the box: on a phone that would open the keyboard over the card.
                    setVoiceStatus(heard ? '' : sayTemplate(text.voicePressAndSay), true);
                    return;
                }
                clearPrompt();
                input.focus();
            };

            listening = recognition;
            openedItself = !!until;
            setVoiceStatus(before ? '' : prompt || sayTemplate(text.voiceSay), true);
            syncVoice();
            try {
                recognition.start();
                if (until) setTimeout(function () {
                    if (listening === recognition) recognition.stop();
                }, Math.max(0, until - Date.now()));
            } catch (e) {
                listening = null;
                syncVoice();
                setVoiceStatus(until ? sayTemplate(text.voicePressAndSay) : text.voiceError, !!until);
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
                stopSpeaking();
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
            var byVoice = spoken;
            if (byVoice && speakerOn) unlockPlayer();
            spoken = false;
            input.value = '';
            fitInput();
            // "Confirm" sent with a card open answers the card, spoken or typed.
            var command = cardCommand(question);
            if (answeredBy(command).length) {
                syncSend();
                answerCards(command, byVoice);
                return;
            }
            ask(question, true, byVoice);
        });

        // A card answered by its button: the mic that opened for it closes.
        list.addEventListener('click', function (e) {
            if (!e.target.closest('.assistant-card-actions button')) return;
            stopSpeaking();
            if (openedItself) stopListening(true);
            clearPrompt();
        });

        // Enter sends; Shift+Enter starts a new line.
        input.addEventListener('keydown', function (e) {
            if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) {
                e.preventDefault();
                if (!pending && input.value.trim()) form.requestSubmit();
            }
        });
        input.addEventListener('input', function () {
            stopSpeaking();
            if (openedItself) stopListening(true);   // typing instead
            if (!input.value.trim()) spoken = false;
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
