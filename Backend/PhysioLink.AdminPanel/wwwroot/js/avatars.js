// Draws the face of every profile without a photo (Views/Shared/_ProfileAvatar.cshtml), in
// the browser: lib/dicebear is the generator, and no request leaves the page.
(function () {
    'use strict';

    // One drawing per profile, however many times it is on the page.
    var drawn = {};

    function draw(img) {
        var seed = img.getAttribute('data-avatar-seed');
        img.src = drawn[seed] || (drawn[seed] = window.plLorelei.dataUri(seed));
    }

    function init() {
        Array.prototype.forEach.call(document.querySelectorAll('img[data-avatar-seed]'), draw);
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
    else init();
})();
