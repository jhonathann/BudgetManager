// Installs the offline worker (service-worker.js; the published one caches the app's files) and offers each
// new version (D13). A file, not an inline script, so the security policy can forbid inline scripts.
//
// The worker serves the app from its cache, so a new version waits until every window of the app is closed.
// Instead, when one is ready this shows "Hay una versión nueva · Actualizar": tapping it lets the new worker
// take over, and the page reloads on it. Switching without asking could mix old and new files mid-session.
if ('serviceWorker' in navigator) {
    navigator.serviceWorker.register('service-worker.js', { updateViaCache: 'none' }).then(registration => {
        if (registration.waiting && navigator.serviceWorker.controller) {
            offer(registration.waiting);
        }

        registration.addEventListener('updatefound', () => {
            const worker = registration.installing;
            worker.addEventListener('statechange', () => {
                // "installed" with a controller: an update (not the first install) is waiting.
                if (worker.state === 'installed' && navigator.serviceWorker.controller) {
                    offer(worker);
                }
            });
        });

        // An installed app can stay open for days: look for a new version whenever it comes back to the screen.
        document.addEventListener('visibilitychange', () => {
            if (document.visibilityState === 'visible') {
                registration.update();
            }
        });
    });

    let reloading = false;
    navigator.serviceWorker.addEventListener('controllerchange', () => {
        if (!reloading) {
            reloading = true;
            window.location.reload();
        }
    });
}

function offer(worker) {
    const bar = document.getElementById('update-bar');
    bar.hidden = false;
    // The logo's dot too (budget.css): a new version waits.
    document.documentElement.classList.add('update-ready');
    bar.querySelector('button').addEventListener('click', () => worker.postMessage('skip-waiting'), { once: true });
}
