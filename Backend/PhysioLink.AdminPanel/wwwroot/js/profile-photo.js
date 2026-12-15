// Settings > My profile: a chosen picture opens in a frame the shape of the avatar. The
// person moves and zooms it until the right part is inside, and what is inside the frame is
// cut out, shrunk to 512px and sent. Phone photos are several MB; the tiles show them at most
// 144px wide. Drawing the picture again also leaves out where it was taken (EXIF).
(function () {
    'use strict';

    var SIDE = 512;
    var MIN_SIDE = 64;
    var MAX_ZOOM = 4;
    var FRAME = 0.78; // the frame's share of the stage (inset 11% on each side, as in the CSS)
    var ALLOWED = ['image/png', 'image/jpeg', 'image/webp'];

    document.addEventListener('DOMContentLoaded', function () {
        var form = document.getElementById('photoUploadForm');
        var button = document.getElementById('photoUploadButton');
        var input = document.getElementById('photoFile');
        var error = document.getElementById('photoError');
        var modal = document.getElementById('cropModal');
        var stage = document.getElementById('cropStage');
        var img = document.getElementById('cropImage');
        var zoomInput = document.getElementById('cropZoom');
        var saveButton = document.getElementById('cropSave');
        var cfg = window.photoConfig;
        if (!form || !input || !modal || !cfg) return;

        // zoom: 1 fits the picture's shorter side to the frame. x, y: how far the picture's
        // middle is from the frame's middle, in frame widths (so a resize keeps the crop).
        var view = { zoom: 1, x: 0, y: 0 };
        var objectUrl = null;
        var saving = false;

        function showError(text) {
            error.textContent = text;
            error.hidden = !text;
        }

        // The label is the visible button: let Enter and Space open the picker.
        button.addEventListener('keydown', function (e) {
            if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); input.click(); }
        });

        function frameSize() { return stage.clientWidth * FRAME; }

        // Pixels on screen per pixel of the picture.
        function scale() { return frameSize() / Math.min(img.naturalWidth, img.naturalHeight) * view.zoom; }

        // The picture must always cover the frame: no empty corner inside it.
        function clamp() {
            view.zoom = Math.min(MAX_ZOOM, Math.max(1, view.zoom));
            var frame = frameSize();
            var s = scale();
            var limitX = Math.max(0, (img.naturalWidth * s / frame - 1) / 2);
            var limitY = Math.max(0, (img.naturalHeight * s / frame - 1) / 2);
            view.x = Math.min(limitX, Math.max(-limitX, view.x));
            view.y = Math.min(limitY, Math.max(-limitY, view.y));
        }

        function render() {
            clamp();
            var stageSize = stage.clientWidth;
            var frame = frameSize();
            var s = scale();
            var w = img.naturalWidth * s;
            var h = img.naturalHeight * s;
            img.style.width = w + 'px';
            img.style.height = h + 'px';
            img.style.left = (stageSize / 2 + view.x * frame - w / 2) + 'px';
            img.style.top = (stageSize / 2 + view.y * frame - h / 2) + 'px';
            zoomInput.value = view.zoom;
        }

        function open(url) {
            objectUrl = url;
            view = { zoom: 1, x: 0, y: 0 };
            modal.classList.add('modal-visible');
            window.plModal.opened(modal);
            render();
        }

        function close() {
            if (saving) return;
            modal.classList.remove('modal-visible');
            window.plModal.closed(modal);
            if (objectUrl) URL.revokeObjectURL(objectUrl);
            objectUrl = null;
            img.removeAttribute('src');
            input.value = '';
        }

        // ── Moving and zooming ───────────────────────────────────────────────
        var pointers = {};
        var pinchStart = null;

        function pointerList() { return Object.keys(pointers).map(function (id) { return pointers[id]; }); }

        stage.addEventListener('pointerdown', function (e) {
            stage.setPointerCapture(e.pointerId);
            pointers[e.pointerId] = { x: e.clientX, y: e.clientY };
            var list = pointerList();
            pinchStart = list.length === 2
                ? { distance: Math.hypot(list[0].x - list[1].x, list[0].y - list[1].y), zoom: view.zoom }
                : null;
        });

        stage.addEventListener('pointermove', function (e) {
            var last = pointers[e.pointerId];
            if (!last) return;
            var frame = frameSize();
            var now = { x: e.clientX, y: e.clientY };
            var list;

            if (pinchStart) {
                pointers[e.pointerId] = now;
                list = pointerList();
                var distance = Math.hypot(list[0].x - list[1].x, list[0].y - list[1].y);
                if (pinchStart.distance > 0) view.zoom = pinchStart.zoom * distance / pinchStart.distance;
            } else {
                view.x += (now.x - last.x) / frame;
                view.y += (now.y - last.y) / frame;
                pointers[e.pointerId] = now;
            }
            render();
        });

        function release(e) {
            delete pointers[e.pointerId];
            pinchStart = null;
            // One finger left after a pinch: carry on dragging from where it is.
        }
        stage.addEventListener('pointerup', release);
        stage.addEventListener('pointercancel', release);

        stage.addEventListener('wheel', function (e) {
            e.preventDefault();
            view.zoom *= Math.exp(-e.deltaY * 0.0015);
            render();
        }, { passive: false });

        zoomInput.addEventListener('input', function () {
            view.zoom = parseFloat(zoomInput.value) || 1;
            render();
        });

        // Keyboard: arrows move, + and - zoom.
        stage.addEventListener('keydown', function (e) {
            var step = e.shiftKey ? 0.1 : 0.02;
            if (e.key === 'ArrowLeft') view.x += step;
            else if (e.key === 'ArrowRight') view.x -= step;
            else if (e.key === 'ArrowUp') view.y += step;
            else if (e.key === 'ArrowDown') view.y -= step;
            else if (e.key === '+' || e.key === '=') view.zoom += 0.1;
            else if (e.key === '-') view.zoom -= 0.1;
            else return;
            e.preventDefault();
            render();
        });

        window.addEventListener('resize', function () {
            if (modal.classList.contains('modal-visible')) render();
        });

        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape' && modal.classList.contains('modal-visible')) close();
        });

        Array.prototype.forEach.call(modal.querySelectorAll('[data-crop-cancel]'), function (b) {
            b.addEventListener('click', close);
        });

        // ── Saving ───────────────────────────────────────────────────────────
        // The part of the picture inside the frame, as a JPEG.
        function cut() {
            var stageSize = stage.clientWidth;
            var frame = frameSize();
            var s = scale();
            var left = stageSize / 2 + view.x * frame - img.naturalWidth * s / 2;
            var top = stageSize / 2 + view.y * frame - img.naturalHeight * s / 2;
            var side = frame / s;
            var sx = ((stageSize - frame) / 2 - left) / s;
            var sy = ((stageSize - frame) / 2 - top) / s;
            var size = Math.max(MIN_SIDE, Math.min(SIDE, Math.floor(side)));

            var canvas = document.createElement('canvas');
            canvas.width = canvas.height = size;
            var ctx = canvas.getContext('2d');
            // A transparent PNG would turn black as a JPEG.
            ctx.fillStyle = '#fff';
            ctx.fillRect(0, 0, size, size);
            ctx.drawImage(img, sx, sy, side, side, 0, 0, size, size);

            return new Promise(function (resolve, reject) {
                canvas.toBlob(function (blob) { blob ? resolve(blob) : reject(new Error('encode')); }, 'image/jpeg', 0.88);
            });
        }

        saveButton.addEventListener('click', function () {
            if (saving) return;
            saving = true;
            saveButton.disabled = true;
            cut().then(function (blob) {
                var transfer = new DataTransfer();
                transfer.items.add(new File([blob], 'photo.jpg', { type: 'image/jpeg' }));
                input.files = transfer.files;
                button.classList.add('is-busy');
                button.setAttribute('aria-busy', 'true');
                form.submit();
            }).catch(function () {
                saving = false;
                saveButton.disabled = false;
                close();
                showError(cfg.failed);
            });
        });

        // ── Choosing a file ──────────────────────────────────────────────────
        input.addEventListener('change', function () {
            if (!input.files || input.files.length === 0) return;
            var file = input.files[0];
            if (ALLOWED.indexOf(file.type) === -1) { showError(cfg.type); input.value = ''; return; }
            showError('');

            var url = URL.createObjectURL(file);
            img.onload = function () {
                if (!img.naturalWidth || !img.naturalHeight) { fail(url); return; }
                open(url);
            };
            img.onerror = function () { fail(url); };
            img.src = url;
        });

        function fail(url) {
            URL.revokeObjectURL(url);
            img.removeAttribute('src');
            input.value = '';
            showError(cfg.failed);
        }
    });
})();
