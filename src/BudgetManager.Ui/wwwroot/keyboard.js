// Keeps the field being typed in visible when the window shrinks for the phone's keyboard (#143). Android's web view
// (the app) scrolls the field into view, then loses that scroll when the window resizes, so a field low in a form
// (Comercio, Nota) ended up hidden under its buttons. After each resize, the focused field of a form (a dialog) is
// brought into view within it. Loaded by both apps' pages; the browser tests run it (D31). A plain script, not a module
// like focus.js: nothing in C# starts, stops or decides it; in a browser that keeps the field in view, it changes nothing.
// It also marks the page while the keyboard is up (#139), so budget.css can hide the tabs then.
window.addEventListener('resize', () => {
    const field = document.activeElement;
    if (field instanceof HTMLElement && field.matches('input, textarea') && field.closest('.mud-dialog')) {
        requestAnimationFrame(() => field.scrollIntoView({ block: 'nearest' }));
    }
});

// The keyboard is up (#139) while a text field has the focus and the window is clearly shorter than it was at that
// width: the page resizes for the keyboard (interactive-widget=resizes-content). Both are needed: a field focused with
// no keyboard (a computer, or after the back gesture closed it) leaves the tabs alone, and so does a shorter window
// with nothing to type in. A new width (the phone turned) starts the measure again. `keyboard-up` on <html> is all it
// sets; budget.css hides the tabs with it, never the new-version or error bars.
(() => {
    const keyboardRoom = 150; // a phone's keyboard takes well over this; a browser's address bar, under it
    let width = window.innerWidth;
    let tallest = window.innerHeight;

    const update = () => {
        if (window.innerWidth !== width) {
            width = window.innerWidth;
            tallest = window.innerHeight;
        }
        tallest = Math.max(tallest, window.innerHeight);
        // A field that brings no keyboard (a checkbox, a read-only field) leaves the window as it was.
        const typing = document.activeElement?.matches('input, textarea') === true;
        document.documentElement.classList.toggle('keyboard-up', typing && window.innerHeight < tallest - keyboardRoom);
    };

    window.addEventListener('resize', update);
    document.addEventListener('focusin', update);
    document.addEventListener('focusout', () => requestAnimationFrame(update)); // once the focus has landed
})();
