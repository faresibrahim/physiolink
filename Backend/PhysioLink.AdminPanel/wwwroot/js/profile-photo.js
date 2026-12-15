// Settings > My profile: crops the chosen picture to a square from the middle, shrinks it and
// sends it. Phone photos are several MB; the tiles show them at most 144px wide. Drawing
// them again also leaves out where they were taken (EXIF), which nobody needs on a tile.
(function () {
    'use strict';

    var SIDE = 512;
    var ALLOWED = ['image/png', 'image/jpeg', 'image/webp'];

    document.addEventListener('DOMContentLoaded', function () {
        var form = document.getElementById('photoUploadForm');
        var button = document.getElementById('photoUploadButton');
        var input = document.getElementById('photoFile');
        var error = document.getElementById('photoError');
        var cfg = window.photoConfig;
        if (!form || !input || !cfg) return;

        function showError(text) {
            error.textContent = text;
            error.hidden = !text;
        }

        // The label is the visible button: let Enter and Space open the picker.
        button.addEventListener('keydown', function (e) {
            if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); input.click(); }
        });

        // Resolves to a JPEG blob of the middle square, or rejects.
        function square(file) {
            return new Promise(function (resolve, reject) {
                var url = URL.createObjectURL(file);
                var img = new Image();
                img.onload = function () {
                    URL.revokeObjectURL(url);
                    var side = Math.min(img.naturalWidth, img.naturalHeight);
                    if (!side) { reject(new Error('empty')); return; }
                    var size = Math.min(side, SIDE);
                    var canvas = document.createElement('canvas');
                    canvas.width = canvas.height = size;
                    var ctx = canvas.getContext('2d');
                    // A transparent PNG would turn black as a JPEG.
                    ctx.fillStyle = '#fff';
                    ctx.fillRect(0, 0, size, size);
                    ctx.drawImage(img, (img.naturalWidth - side) / 2, (img.naturalHeight - side) / 2, side, side, 0, 0, size, size);
                    canvas.toBlob(function (blob) { blob ? resolve(blob) : reject(new Error('encode')); }, 'image/jpeg', 0.88);
                };
                img.onerror = function () { URL.revokeObjectURL(url); reject(new Error('decode')); };
                img.src = url;
            });
        }

        input.addEventListener('change', function () {
            if (!input.files || input.files.length === 0) return;
            var file = input.files[0];
            if (ALLOWED.indexOf(file.type) === -1) { showError(cfg.type); input.value = ''; return; }
            showError('');
            button.classList.add('is-busy');
            button.setAttribute('aria-busy', 'true');

            square(file).then(function (blob) {
                var transfer = new DataTransfer();
                transfer.items.add(new File([blob], 'photo.jpg', { type: 'image/jpeg' }));
                input.files = transfer.files;
                form.submit();
            }).catch(function () {
                button.classList.remove('is-busy');
                button.removeAttribute('aria-busy');
                input.value = '';
                showError(cfg.failed);
            });
        });
    });
})();
