// What this browser remembers between starts so the app works offline (D6): small texts in localStorage, by name.
// Storage only: BrowserMemory (C#, tested) turns its failures (storage turned off, full) into nothing remembered. The
// browser tests run it (tests/BudgetManager.Browser.Tests, D31).

const prefix = 'budget-';

export function recall(name) {
    return localStorage.getItem(prefix + name);
}

export function remember(name, text) {
    if (text === null) {
        localStorage.removeItem(prefix + name);
    } else {
        localStorage.setItem(prefix + name, text);
    }
}
