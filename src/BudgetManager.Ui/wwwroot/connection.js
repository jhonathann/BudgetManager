// Tells the app when the device's connection comes back (the page's online event: a browser's, or the Android app's
// WebView, which follows the phone's network), so what was kept offline is sent (D6). Transport only: AppConnection
// (C#, tested) says who listens. The browser tests run it (tests/BudgetManager.Browser.Tests, D31).

let listener = null;

export function watch(app) {
    unwatch();
    listener = () => app.invokeMethodAsync('OnBack');
    window.addEventListener('online', listener);
}

export function unwatch() {
    if (listener) {
        window.removeEventListener('online', listener);
        listener = null;
    }
}
