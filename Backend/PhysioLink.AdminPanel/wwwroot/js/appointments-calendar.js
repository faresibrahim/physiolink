// The appointments calendar (Views/Appointments/Index.cshtml): month, week and list
// views, adapted from calendar-export. The page renders the frame and the filters; this
// loads a month of appointments at a time and draws them. Opening, booking and changing an
// appointment is the page's own dialog. Dates are 'yyyy-MM-dd' and times 'HH:mm', both
// clinic wall-clock. Names go in as text, never as HTML.
(function () {
    'use strict';

    var COLORS = 10;               // .tc-0 to .tc-9 in physiolink.css
    var MAX_IN_DAY = 3;            // chips in a month cell before "+N more"
    var VIEW_KEY = 'pl-cal-view';
    var FILTER_KEY = 'pl-cal-filters';
    var GROUPS = { Requested: 'pending', Confirmed: 'confirmed', Completed: 'done' };
    var BADGES = { Requested: 'warning', Confirmed: 'primary', Completed: 'success', Rejected: 'danger' };

    var config, locale;

    // ---------- helpers ----------
    function byId(id) { return document.getElementById(id); }
    function el(tag, className, text) {
        var node = document.createElement(tag);
        if (className) node.className = className;
        if (text != null) node.textContent = text;
        return node;
    }
    function button(className, text) {
        var b = el('button', className, text);
        b.type = 'button';
        return b;
    }
    function each(selector, fn) { Array.prototype.forEach.call(document.querySelectorAll(selector), fn); }
    function pad(n) { return (n < 10 ? '0' : '') + n; }
    function iso(d) { return d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate()); }
    function parse(s) { var p = s.split('-'); return new Date(+p[0], p[1] - 1, +p[2]); }
    function addDays(d, n) { return new Date(d.getFullYear(), d.getMonth(), d.getDate() + n); }
    function addMonths(d, n) {
        var last = new Date(d.getFullYear(), d.getMonth() + n + 1, 0).getDate();
        return new Date(d.getFullYear(), d.getMonth() + n, Math.min(d.getDate(), last));
    }
    function startOfWeek(d) { return addDays(d, -((d.getDay() + 6) % 7)); }
    function fmt(d, options) { return d.toLocaleDateString(locale, options); }
    function longDay(d) { return fmt(d, { weekday: 'long', day: 'numeric', month: 'long' }); }
    function fill(template, value) { return template.replace('{0}', value); }

    // The whole weeks a month touches.
    function monthDays(month) {
        var first = new Date(month.getFullYear(), month.getMonth(), 1);
        var last = new Date(month.getFullYear(), month.getMonth() + 1, 0);
        var days = [];
        for (var d = startOfWeek(first); d <= last || days.length % 7; d = addDays(d, 1)) days.push(d);
        return days;
    }

    function read(storage, key) {
        try { return JSON.parse(window[storage].getItem(key)); } catch (e) { return null; }
    }
    function write(storage, key, value) {
        try { window[storage].setItem(key, JSON.stringify(value)); } catch (e) { /* storage blocked */ }
    }

    function init() {
        config = JSON.parse(byId('apptCalendarData').textContent);
        locale = config.locale;

        var body = byId('calBody');
        var today = config.today;
        var cursor = parse(config.date);
        var narrow = window.matchMedia('(max-width: 768px)');
        // A month of names doesn't fit on a phone, so it opens on the list.
        var view = config.view || (narrow.matches ? 'list' : read('localStorage', VIEW_KEY)) || 'month';
        if (['month', 'week', 'list'].indexOf(view) === -1) view = 'month';
        // The list skips the days of the month before this one.
        var listFrom = config.date < today ? config.date : today;

        var items = [];
        var loaded = null;         // the range items covers
        var request = 0;

        var colors = {}, colorsByName = {};
        config.therapists.forEach(function (t) {
            colors[t.id] = 'tc-' + (t.color % COLORS);
            colorsByName[t.name] = t.id;
        });

        // ---------- filters ----------
        var offTherapists = {}, offStatuses = {};

        function readFilters() {
            offTherapists = {};
            offStatuses = {};
            each('[data-cal-therapist]', function (box) { if (!box.checked) offTherapists[box.dataset.calTherapist] = true; });
            each('[data-cal-status]', function (box) { if (!box.checked) offStatuses[box.dataset.calStatus] = true; });
            var all = byId('calAllTherapists');
            if (all) all.hidden = !Object.keys(offTherapists).length;
        }

        function filtersChanged() {
            readFilters();
            write('sessionStorage', FILTER_KEY, { therapists: Object.keys(offTherapists), statuses: Object.keys(offStatuses) });
            draw();
        }

        // Kept for the tab, so confirming or booking doesn't undo them.
        (function restoreFilters() {
            var saved = read('sessionStorage', FILTER_KEY);
            if (saved) {
                each('[data-cal-therapist]', function (box) { box.checked = saved.therapists.indexOf(box.dataset.calTherapist) === -1; });
                each('[data-cal-status]', function (box) { box.checked = saved.statuses.indexOf(box.dataset.calStatus) === -1; });
            }
            readFilters();
        })();

        // The therapist on the list this appointment belongs to: by id, or by name for
        // the oldest ones. 'other' is someone who left or, for a therapist, a colleague.
        function therapistOf(a) {
            if (a.therapistId && colors[a.therapistId]) return a.therapistId;
            return (a.therapist && colorsByName[a.therapist.trim()]) || 'other';
        }

        function visible() {
            return items.filter(function (a) { return !offStatuses[a.group] && !offTherapists[a.owner]; });
        }
        function on(list, key) { return list.filter(function (a) { return a.date === key; }); }

        // ---------- pieces ----------
        function describe(a) {
            var parts = [a.time, a.patient, a.therapist, a.title, config.statuses[a.status] || a.status];
            if (a.missingNote) parts.push(config.text.noNote);
            return parts.filter(Boolean).join(' \u00B7 ');
        }

        function chip(a) {
            var b = button('cal-event ' + a.color + ' is-' + a.group);
            b.dataset.id = a.id;
            b.title = describe(a);
            b.setAttribute('aria-label', longDay(parse(a.date)) + ', ' + b.title);
            var time = el('span', 'cal-event-time', a.time);
            time.dir = 'ltr';
            b.appendChild(time);
            b.appendChild(el('bdi', 'cal-event-name', a.patient));
            return b;
        }

        // Past days have nothing left to book.
        function bookable(cell, date, time) {
            if (date < today) return;
            cell.classList.add('is-bookable');
            cell.dataset.book = date;
            if (time) cell.dataset.time = time;
        }

        function drawMonth() {
            var grid = el('div', 'cal-month');
            var list = visible();
            var days = monthDays(cursor);
            days.slice(0, 7).forEach(function (d) { grid.appendChild(el('div', 'cal-dow', fmt(d, { weekday: 'short' }))); });
            days.forEach(function (d) {
                var key = iso(d);
                var cell = el('div', 'cal-cell');
                cell.dataset.day = key;
                if (d.getMonth() !== cursor.getMonth()) cell.classList.add('is-outside');
                if (key === today) cell.classList.add('is-today');
                bookable(cell, key);

                var number = button('cal-daynum', String(d.getDate()));
                number.dataset.week = key;
                number.setAttribute('aria-label', fill(config.text.openWeek, longDay(d)));
                cell.appendChild(number);

                var dayItems = on(list, key);
                // "+1 more" would take the line the last one fits on.
                var shown = dayItems.length === MAX_IN_DAY + 1 ? dayItems : dayItems.slice(0, MAX_IN_DAY);
                shown.forEach(function (a) { cell.appendChild(chip(a)); });
                if (dayItems.length > shown.length) {
                    var rest = dayItems.length - shown.length;
                    var more = button('cal-more', narrow.matches ? '+' + rest : fill(config.text.more, rest));
                    more.dataset.week = key;
                    cell.appendChild(more);
                }
                grid.appendChild(cell);
            });
            body.appendChild(grid);
        }

        // One row per hour, as tall as its busiest day: sessions are booked by the hour,
        // so several therapists at once stack at full width instead of shrinking.
        function drawWeek() {
            var from = startOfWeek(cursor);
            var days = [0, 1, 2, 3, 4, 5, 6].map(function (i) { return iso(addDays(from, i)); });
            var list = visible().filter(function (a) { return a.date >= days[0] && a.date <= days[6]; });
            var first = config.openHour, last = config.closeHour;
            list.forEach(function (a) {
                first = Math.min(first, a.hour);
                last = Math.max(last, a.hour + 1);
            });

            var scroll = el('div', 'cal-week-scroll');
            var grid = el('div', 'cal-week');
            grid.appendChild(el('div', 'cal-week-head'));
            days.forEach(function (key) {
                var d = parse(key);
                var head = el('div', 'cal-week-head');
                head.appendChild(el('span', null, fmt(d, { weekday: 'short' })));
                head.appendChild(el('span', 'cal-week-date', String(d.getDate())));
                if (key === today) head.classList.add('is-today');
                grid.appendChild(head);
            });
            for (var hour = first; hour < last; hour++) {
                var label = el('div', 'cal-hour', pad(hour) + ':00');
                label.dir = 'ltr';
                grid.appendChild(label);
                days.forEach(function (key) {
                    var cell = el('div', 'cal-slot');
                    if (key === today) cell.classList.add('is-today');
                    bookable(cell, key, pad(hour) + ':00');
                    list.forEach(function (a) {
                        if (a.date !== key || a.hour !== hour) return;
                        var c = chip(a);
                        if (a.time.slice(3) === '00') c.classList.add('is-on-hour');
                        cell.appendChild(c);
                    });
                    grid.appendChild(cell);
                });
            }
            scroll.appendChild(grid);
            body.appendChild(scroll);
        }

        function drawList() {
            var month = iso(cursor).slice(0, 7);
            var inMonth = items.filter(function (a) { return a.date.slice(0, 7) === month; });
            var list = visible().filter(function (a) { return a.date.slice(0, 7) === month; });
            var skipping = listFrom && listFrom.slice(0, 7) === month;
            var shown = skipping ? list.filter(function (a) { return a.date >= listFrom; }) : list;
            var wrap = el('div', 'cal-list');

            if (shown.length < list.length) {
                var earlier = button('cal-link cal-earlier', config.text.earlier);
                earlier.addEventListener('click', function () { listFrom = null; draw(); });
                wrap.appendChild(earlier);
            }

            var lastDate = null;
            shown.forEach(function (a) {
                if (a.date !== lastDate) {
                    lastDate = a.date;
                    var heading = longDay(parse(a.date));
                    wrap.appendChild(el('h3', 'cal-list-day', a.date === today ? config.text.today + ' \u00B7 ' + heading : heading));
                }
                var row = button('cal-row ' + a.color + ' is-' + a.group);
                row.dataset.id = a.id;
                var time = el('span', 'cal-row-time', a.time);
                time.dir = 'ltr';
                row.appendChild(time);
                var who = el('span', 'cal-row-who');
                // The bdi inside keeps an Arabic name on the row's own side.
                var name = el('span', 'cal-row-name');
                name.appendChild(el('bdi', null, a.patient));
                who.appendChild(name);
                var sub = el('span', 'cal-row-sub');
                [a.therapist, a.title].filter(Boolean).forEach(function (text, i) {
                    if (i) sub.appendChild(document.createTextNode(' \u00B7 '));
                    sub.appendChild(el('bdi', null, text));
                });
                who.appendChild(sub);
                row.appendChild(who);
                var badges = el('span', 'cal-row-badges');
                if (a.missingNote) badges.appendChild(el('span', 'dt-badge dt-badge-warning', config.text.noNote));
                badges.appendChild(el('span', 'dt-badge dt-badge-' + (BADGES[a.status] || 'secondary'), config.statuses[a.status] || a.status));
                row.appendChild(badges);
                wrap.appendChild(row);
            });

            if (!shown.length && loaded) {
                wrap.appendChild(el('p', 'cal-empty', inMonth.length && !list.length ? config.text.emptyFiltered : config.text.empty));
            }
            body.appendChild(wrap);
        }

        // ---------- small month ----------
        var mini = byId('calMini');
        var miniMonth = null;      // the month it was paged to; null follows the calendar

        function arrow(step, label) {
            var b = button('cal-mini-nav dt-page-icon');
            b.setAttribute('aria-label', label);
            b.appendChild(byId(step < 0 ? 'calPrev' : 'calNext').querySelector('svg').cloneNode(true));
            b.addEventListener('click', function () {
                miniMonth = addMonths(miniMonth || cursor, step);
                drawMini();
                mini.querySelectorAll('.cal-mini-nav')[step < 0 ? 0 : 1].focus();
            });
            return b;
        }

        function drawMini() {
            var month = miniMonth || cursor;
            mini.textContent = '';
            var head = el('div', 'cal-mini-head');
            head.appendChild(arrow(-1, config.text.previousMonth));
            head.appendChild(el('span', null, fmt(month, { month: 'long', year: 'numeric' })));
            head.appendChild(arrow(1, config.text.nextMonth));
            mini.appendChild(head);

            var grid = el('div', 'cal-mini-grid');
            var days = monthDays(month);
            days.slice(0, 7).forEach(function (d) { grid.appendChild(el('span', 'cal-mini-dow', fmt(d, { weekday: 'narrow' }))); });
            days.forEach(function (d) {
                var key = iso(d);
                var b = button('cal-mini-day', String(d.getDate()));
                b.setAttribute('aria-label', fmt(d, { day: 'numeric', month: 'long', year: 'numeric' }));
                if (d.getMonth() !== month.getMonth()) b.classList.add('is-outside');
                if (key === today) b.classList.add('is-today');
                if (key === iso(cursor)) {
                    b.classList.add('is-selected');
                    b.setAttribute('aria-current', 'date');
                }
                b.addEventListener('click', function () {
                    listFrom = key;
                    go(d);
                    var selected = mini.querySelector('.is-selected');
                    if (selected) selected.focus();
                });
                grid.appendChild(b);
            });
            mini.appendChild(grid);
        }

        // ---------- drawing and moving ----------
        function drawTitle() {
            if (view === 'week') {
                var from = startOfWeek(cursor);
                byId('calTitle').textContent = new Intl.DateTimeFormat(locale, { day: 'numeric', month: 'short', year: 'numeric' })
                    .formatRange(from, addDays(from, 6));
            } else {
                byId('calTitle').textContent = fmt(cursor, { month: 'long', year: 'numeric' });
            }
            byId('calPrev').setAttribute('aria-label', view === 'week' ? config.text.previousWeek : config.text.previousMonth);
            byId('calNext').setAttribute('aria-label', view === 'week' ? config.text.nextWeek : config.text.nextMonth);
        }

        function draw() {
            body.textContent = '';
            each('[data-cal-view-button]', function (b) { b.setAttribute('aria-pressed', String(b.dataset.calViewButton === view)); });
            drawTitle();
            if (view === 'week') drawWeek();
            else if (view === 'list') drawList();
            else drawMonth();
        }

        // Every move ends here: redraw, remember the place, and load the month if needed.
        function go(date, nextView) {
            cursor = date;
            if (nextView) view = nextView;
            miniMonth = null;
            var key = iso(cursor);
            history.replaceState(null, '', location.pathname + '?view=' + view + '&date=' + key + location.hash);
            each('[data-cal-field="view"]', function (input) { input.value = view; });
            each('[data-cal-field="date"]', function (input) { input.value = key; });
            drawMini();
            load();
            draw();
        }

        function load(force) {
            var days = monthDays(cursor);
            var from = iso(days[0]), to = iso(addDays(days[days.length - 1], 1));
            var range = from + '/' + to;
            if (range === loaded && !force) {
                // Moved back before the other month arrived: drop that answer.
                request++;
                byId('calLoading').hidden = true;
                byId('calError').hidden = true;
                return;
            }

            var mine = ++request;
            items = [];
            loaded = null;
            byId('calError').hidden = true;
            byId('calLoading').hidden = false;

            fetch(config.url + '?from=' + from + '&to=' + to, { headers: { 'X-Requested-With': 'XMLHttpRequest' }, credentials: 'same-origin' })
                .then(function (response) {
                    if (response.status === 401) { location.reload(); return null; }
                    if (!response.ok) throw new Error('HTTP ' + response.status);
                    return response.json();
                })
                .then(function (list) {
                    if (!list || mine !== request) return;
                    items = list;
                    items.forEach(function (a) {
                        a.group = GROUPS[a.status] || 'closed';
                        a.owner = therapistOf(a);
                        a.color = colors[a.owner] || 'tc-other';
                        a.hour = +a.time.slice(0, 2);
                    });
                    loaded = range;
                    byId('calLoading').hidden = true;
                    var former = byId('calFormerTherapists');
                    if (former) former.hidden = !offTherapists.other && !items.some(function (a) { return a.owner === 'other'; });
                    draw();
                })
                .catch(function (error) {
                    if (mine !== request) return;
                    console.error('[calendar] failed to load:', error);
                    byId('calLoading').hidden = true;
                    byId('calError').hidden = false;
                });
        }

        function move(step) {
            // Whole months from the 1st, so 31 January doesn't drift to the 28th.
            go(view === 'week' ? addDays(cursor, step * 7) : new Date(cursor.getFullYear(), cursor.getMonth() + step, 1));
        }

        // ---------- events ----------
        byId('calPrev').addEventListener('click', function () { move(-1); });
        byId('calNext').addEventListener('click', function () { move(1); });
        byId('calToday').addEventListener('click', function () { listFrom = today; go(parse(today)); });
        byId('calRetry').addEventListener('click', function () { load(true); });
        each('[data-cal-view-button]', function (b) {
            b.addEventListener('click', function () {
                write('localStorage', VIEW_KEY, b.dataset.calViewButton);
                go(cursor, b.dataset.calViewButton);
            });
        });
        each('[data-cal-therapist], [data-cal-status]', function (box) { box.addEventListener('change', filtersChanged); });
        each('[data-cal-only]', function (b) {
            b.addEventListener('click', function () {
                each('[data-cal-therapist]', function (box) { box.checked = box.dataset.calTherapist === b.dataset.calOnly; });
                filtersChanged();
            });
        });
        if (byId('calAllTherapists')) byId('calAllTherapists').addEventListener('click', function () {
            each('[data-cal-therapist]', function (box) { box.checked = true; });
            filtersChanged();
            document.querySelector('[data-cal-therapist]').focus();
        });

        body.addEventListener('click', function (e) {
            var target = e.target.closest('[data-id], [data-week], [data-day], [data-book]');
            if (!target) return;
            // On a phone the chips of a month are bars too small to tap: open the day's list.
            var cell = e.target.closest('[data-day]');
            if (cell && narrow.matches) {
                listFrom = cell.dataset.day;
                go(parse(cell.dataset.day), 'list');
            } else if (target.dataset.id) {
                window.openEditAppointmentModal(target.dataset.id, target);
            } else if (target.dataset.week) {
                go(parse(target.dataset.week), 'week');
            } else if (target.dataset.book) {
                window.openAppointmentModal({ date: target.dataset.book, time: target.dataset.time });
            }
        });

        byId('calFiltersToggle').addEventListener('click', function () {
            var open = byId('apptCalendar').classList.toggle('is-filtering');
            this.setAttribute('aria-expanded', String(open));
        });
        narrow.addEventListener('change', draw);

        // Restored by the Back button: what it shows may have changed since.
        window.addEventListener('pageshow', function (e) { if (e.persisted) load(true); });

        go(cursor);
    }

    // A 'yyyy-MM-dd' day as the calendar writes it, for the booking dialog.
    window.plCalendarDay = function (key) { return longDay(parse(key)); };

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();
