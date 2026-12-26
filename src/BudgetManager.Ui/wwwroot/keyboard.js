// Keeps the field being typed in visible when the window shrinks for the phone's keyboard (#143). Android's web view
// (the app) scrolls the field into view, then loses that scroll when the window resizes, so a field low in a form
// (Comercio, Nota) ended up hidden under its buttons. After each resize, the focused field of a form (a dialog) is
// brought into view within it. Loaded by both apps' pages; the browser tests run it (D31). A plain script, not a module
// like focus.js: nothing in C# starts, stops or decides it; in a browser that keeps the field in view, it changes nothing.
window.addEventListener('resize', () => {
    const field = document.activeElement;
    if (field instanceof HTMLElement && field.matches('input, textarea') && field.closest('.mud-dialog')) {
        requestAnimationFrame(() => field.scrollIntoView({ block: 'nearest' }));
    }
});
