// The phone's keyboard, in both apps' pages (the browser tests run it, D31). A plain script, not a module like focus.js:
// nothing in C# starts, stops or decides it. Two jobs, on the same reading of "a text field has the focus":
// - #143: keeps the field being typed in visible when the window shrinks for the keyboard. Android's web view (the
//   app) scrolls the field into view, then loses that scroll when the window resizes, so a field low in a form
//   (Comercio, Nota) ended up hidden under its buttons. After each resize, the focused field of a form (a dialog) is
//   brought into view within it; in a browser that keeps the field in view, that changes nothing.
// - #139: marks the page while the keyboard is up, so budget.css can hide the tabs then.
(() => {
    // An input or a textarea. One that brings no keyboard (a checkbox, a read-only field) leaves the window as it was,
    // so the keyboard's mark below still needs the window to shrink.
    const typingField = () => {
        const field = document.activeElement;
        return field instanceof HTMLElement && field.matches('input, textarea') ? field : null;
    };

    window.addEventListener('resize', () => {
        const field = typingField();
        if (field?.closest('.mud-dialog')) {
            requestAnimationFrame(() => field.scrollIntoView({ block: 'nearest' }));
        }
    });

    // The keyboard is up while a text field has the focus and the window is clearly shorter than it is with no keyboard
    // at that width (the page resizes for it: interactive-widget=resizes-content). Both are needed: a field focused with
    // no keyboard (a computer, or after the back gesture closed it) leaves the tabs, and so does a shorter window with
    // nothing to type in. With nothing typed in the keyboard can't be up, so the height a resize brings then is the real
    // one (a split screen, a docked tool): it's what the keyboard's height is measured from. Only a resize (or the page
    // loading) measures it: when the focus leaves a field and comes back before the keyboard has finished closing (the
    // «−» beside «Saldo inicial», which hands the focus back), the window is still short. Each width keeps its own, so
    // the phone turned with the keyboard up still knows its height. `keyboard-up` on <html> is all it sets; budget.css hides the
    // tabs with it, never the new-version or error bars.
    const keyboardRoom = 150; // a phone's keyboard takes well over this; a browser's address bar, under it
    const fullHeight = new Map(); // width → the window's height there with no keyboard

    const update = measuring => {
        const [width, height] = [window.innerWidth, window.innerHeight];
        const typing = typingField() !== null;
        if (!typing) {
            if (measuring) {
                fullHeight.set(width, height);
            }
        } else if (!fullHeight.has(width) || height > fullHeight.get(width)) {
            fullHeight.set(width, height); // a width first met while typing: the tallest it has been
        }
        document.documentElement.classList.toggle('keyboard-up', typing && height < fullHeight.get(width) - keyboardRoom);
    };

    update(true);
    window.addEventListener('resize', () => update(true));
    document.addEventListener('focusin', () => update(false));
    document.addEventListener('focusout', () => requestAnimationFrame(() => update(false))); // once the focus has landed
})();
