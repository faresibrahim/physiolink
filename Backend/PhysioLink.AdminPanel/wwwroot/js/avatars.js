// A profile's photo that can't be loaded is dropped, which leaves the icon behind it
// (Views/Shared/_ProfileAvatar.cshtml). "error" doesn't bubble, so it is caught on the way down.
(function () {
    'use strict';

    document.addEventListener('error', function (e) {
        var img = e.target;
        if (img && img.tagName === 'IMG' && img.parentNode && img.parentNode.classList.contains('pp-avatar'))
            img.remove();
    }, true);
})();
