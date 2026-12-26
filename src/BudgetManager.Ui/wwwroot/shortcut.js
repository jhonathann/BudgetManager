// Ctrl+Enter opens «Nuevo movimiento» on a computer (#135). Transport only: NewMovementKey (C#, tested) decides what
// happens (never over an open dialog). Heard on wide screens only (860px and up, budget.css's sidebar layout), and
// never while typing in a field: there the key stays the field's. The browser tests run it
// (tests/BudgetManager.Browser.Tests, D31).

let listener = null;

export function watch(app) {
    unwatch();
    listener = event => {
        if (event.key !== 'Enter' || !event.ctrlKey || event.altKey || event.shiftKey || event.metaKey
            || event.repeat || event.isComposing || event.defaultPrevented
            || !window.matchMedia('(min-width: 860px)').matches || typing(event.target)) {
            return;
        }

        event.preventDefault();
        app.invokeMethodAsync('OnPressed');
    };
    document.addEventListener('keydown', listener);
}

export function unwatch() {
    if (listener) {
        document.removeEventListener('keydown', listener);
        listener = null;
    }
}

function typing(target) {
    return target instanceof Element
        && (target.isContentEditable || target.closest('input, textarea, select, [contenteditable]') !== null);
}
