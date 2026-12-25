// What this browser remembers between starts so the app works offline (D6): small texts in localStorage, by name.
// Storage only: BrowserMemory (C#, tested) turns its failures (storage turned off, full) into nothing remembered. The
// browser tests run it (tests/BudgetManager.Browser.Tests, D31).

const prefix = 'budget-';

export function recall(name) {
    return localStorage.getItem(prefix + name);
}

/** Forgets every name this app remembers (and nothing else of the site's). */
export function forgetAll() {
    for (const key of Object.keys(localStorage)) {
        if (key.startsWith(prefix)) {
            localStorage.removeItem(key);
        }
    }
}

export function remember(name, text) {
    if (text === null) {
        localStorage.removeItem(prefix + name);
    } else {
        localStorage.setItem(prefix + name, text);
    }
}
