// Tells the app when it comes back to the front (its tab, or the installed app, becomes visible again), so the
// screen showing shared data can reload it (D29). Transport only: AppFocus (C#, tested) decides what happens. No
// automated test runs this file: check it by hand (docs/development.md) whenever it changes.

let listener = null;

export function watch(app) {
    unwatch();
    listener = () => {
        if (document.visibilityState === 'visible') {
            app.invokeMethodAsync('OnReturned');
        }
    };
    document.addEventListener('visibilitychange', listener);
}

export function unwatch() {
    if (listener) {
        document.removeEventListener('visibilitychange', listener);
        listener = null;
    }
}
