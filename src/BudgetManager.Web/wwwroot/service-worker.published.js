// Caution! Be sure you understand the caveats before publishing an application with
// offline support. See https://aka.ms/blazor-offline-considerations

self.importScripts('./service-worker-assets.js');
self.addEventListener('install', event => event.waitUntil(onInstall(event)));
self.addEventListener('activate', event => event.waitUntil(onActivate(event)));
self.addEventListener('fetch', event => event.respondWith(onFetch(event)));

// The page asks a waiting new version to take over when the user taps "Actualizar" (register-service-worker.js).
self.addEventListener('message', event => {
    if (event.data === 'skip-waiting') {
        self.skipWaiting();
    }
});

const cacheNamePrefix = 'offline-cache-';
const cacheName = `${cacheNamePrefix}${self.assetsManifest.version}`;
const offlineAssetsInclude = [ /\.dll$/, /\.pdb$/, /\.wasm/, /\.html/, /\.js$/, /\.json$/, /\.css$/, /\.woff$/, /\.png$/, /\.jpe?g$/, /\.gif$/, /\.ico$/, /\.blat$/, /\.dat$/, /\.webmanifest$/ ];
// The screens are in Spanish (D28): of the three globalization data files only icudt_EFIGS (Western
// languages) is needed. A browser in another language downloads its own file when the app asks for it.
const offlineAssetsExclude = [ /^service-worker\.js$/, /icudt_(?!EFIGS)/ ];

// Replace with your base path if you are hosting on a subfolder. Ensure there is a trailing '/'.
const base = "/";
const baseUrl = new URL(base, self.origin);
const manifestUrlList = self.assetsManifest.assets.map(asset => new URL(asset.url, baseUrl).href);
const offlineAssets = self.assetsManifest.assets
    .filter(asset => offlineAssetsInclude.some(pattern => pattern.test(asset.url)))
    .filter(asset => !offlineAssetsExclude.some(pattern => pattern.test(asset.url)));

// Each file kept for offline use, by its full address, with the hash it was published with (#58). The manifest comes
// with this script, which the browser keeps itself: a page's script can change the cache, not these hashes.
const offlineHashes = new Map(offlineAssets.map(asset => [new URL(asset.url, baseUrl).href, asset.hash]));

async function onInstall(event) {
    console.info('Service worker: Install');

    // Fetch and cache all matching items from the assets manifest
    const assetsRequests = offlineAssets.map(asset => new Request(asset.url, { integrity: asset.hash, cache: 'no-cache' }));
    await caches.open(cacheName).then(cache => cache.addAll(assetsRequests));
}

async function onActivate(event) {
    console.info('Service worker: Activate');

    // Delete unused caches
    const cacheKeys = await caches.keys();
    await Promise.all(cacheKeys
        .filter(key => key.startsWith(cacheNamePrefix) && key !== cacheName)
        .map(key => caches.delete(key)));
}

async function onFetch(event) {
    // The API's answers are never cached (D28): they always go to the network. The server reads paths without
    // regard to case, so this does too.
    const path = new URL(event.request.url).pathname.toLowerCase();
    if (path === '/api' || path.startsWith('/api/')) {
        return fetch(event.request);
    }

    if (event.request.method !== 'GET') {
        return fetch(event.request);
    }

    // For all navigation requests, try to serve index.html from cache,
    // unless that request is for an offline resource.
    // If you need some URLs to be server-rendered, edit the following check to exclude those URLs
    const shouldServeIndexHtml = event.request.mode === 'navigate'
        && !manifestUrlList.some(url => url === event.request.url);

    // Only the published files are served from the cache (anything else a script put there is ignored), and each
    // only as it was published: its hash is checked every time (12.7 MB hash in about 50 ms on a slow phone).
    const url = shouldServeIndexHtml ? new URL('index.html', baseUrl).href : event.request.url;
    const hash = offlineHashes.get(url);
    if (hash === undefined) {
        return fetch(event.request);
    }

    const cache = await caches.open(cacheName);
    const response = await asPublished(await cache.match(url), hash) ?? await fetchAgain(cache, url, hash);
    return event.request.mode === 'navigate' ? withSecurityHeaders(response) : response;
}

// The cached response if its body is the published one (a new response with the same body), or null.
async function asPublished(response, hash) {
    if (!response) {
        return null;
    }

    const body = await response.arrayBuffer();
    const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', body));
    const actual = `sha256-${btoa(String.fromCharCode(...digest))}`;
    return actual === hash
        ? new Response(body, { status: response.status, statusText: response.statusText, headers: response.headers })
        : null;
}

// A missing or altered file, fetched again and kept: the browser checks it against the published hash, so offline,
// or with anything else in its place, the request fails rather than serving what was in the cache.
async function fetchAgain(cache, url, hash) {
    const response = await fetch(new Request(url, { integrity: hash, cache: 'no-cache' }));
    if (response.ok) {
        await cache.put(url, response.clone());
    }

    return response;
}

// A page served from the cache carries the API's browser security headers again (SecurityHeaders.cs; a test
// keeps these the same), so a script someone managed to put in the cache can't run inline.
const securityHeaders = {
    'Content-Security-Policy': "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; connect-src 'self'; manifest-src 'self'; worker-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'",
    'Cross-Origin-Opener-Policy': 'same-origin',
    'Permissions-Policy': 'camera=(), microphone=(), geolocation=(), payment=(), usb=()',
};

function withSecurityHeaders(response) {
    const headers = new Headers(response.headers);
    for (const [name, value] of Object.entries(securityHeaders)) {
        headers.set(name, value);
    }

    return new Response(response.body, { status: response.status, statusText: response.statusText, headers });
}
