// Ctrl+Enter opens «Nuevo movimiento» on a computer (#135). Transport only: NewMovementKey (C#, tested) decides what
// happens (never over an open dialog). Heard on wide screens only (860px and up, budget.css's sidebar layout), and
// left alone where the key is someone else's: a field being typed in, and a focused link (the browser's Ctrl+Enter
// opens it in a new tab). The browser tests run it (tests/BudgetManager.Browser.Tests, D31).

let listener = null;

// Inputs that aren't typed in: a switch or a checkbox keeps the focus after a click, and the key is still the app's.
const notTyped = ['checkbox', 'radio', 'range', 'button', 'submit', 'reset', 'color', 'file', 'image'];

export function watch(app) {
    unwatch();
    listener = event => {
        if (event.key !== 'Enter' || !event.ctrlKey || event.altKey || event.shiftKey || event.metaKey
            || event.repeat || event.isComposing || event.defaultPrevented
            || !window.matchMedia('(min-width: 860px)').matches || theirs(event.target)) {
            return;
        }

        event.preventDefault();
        app.invokeMethodAsync('OnPressed').catch(() => { }); // the app already closing: nothing to do
    };
    document.addEventListener('keydown', listener);
}

export function unwatch() {
    if (listener) {
        document.removeEventListener('keydown', listener);
        listener = null;
    }
}

function theirs(target) {
    return target instanceof Element
        && (target.isContentEditable
            || target.closest('textarea, select, a[href]') !== null
            || (target instanceof HTMLInputElement && !notTyped.includes(target.type)));
}
