// Installs the offline worker (service-worker.js; the published one caches the app's files). A file, not an
// inline script, so the security policy can forbid inline scripts.
if ('serviceWorker' in navigator) {
    navigator.serviceWorker.register('service-worker.js', { updateViaCache: 'none' });
}
