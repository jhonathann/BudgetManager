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
const offlineAssetsInclude = [ /\.dll$/, /\.pdb$/, /\.wasm/, /\.html/, /\.js$/, /\.json$/, /\.css$/, /\.woff2?$/, /\.png$/, /\.jpe?g$/, /\.gif$/, /\.ico$/, /\.blat$/, /\.dat$/, /\.webmanifest$/ ];
// The content type the worker serves each kind of kept file with (#58: it never uses what's stored beside a file).
// A kind of file added above needs its type here, or it is served as application/octet-stream.
const contentTypes = {
    '.html': 'text/html; charset=utf-8',
    '.js': 'text/javascript; charset=utf-8',
    '.css': 'text/css; charset=utf-8',
    '.json': 'application/json; charset=utf-8',
    '.webmanifest': 'application/manifest+json; charset=utf-8',
    '.wasm': 'application/wasm',
    '.png': 'image/png',
    '.jpg': 'image/jpeg',
    '.jpeg': 'image/jpeg',
    '.gif': 'image/gif',
    '.ico': 'image/x-icon',
    '.woff': 'font/woff',
    '.woff2': 'font/woff2',
};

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
    const assetsRequests = offlineAssets.map(asset => publishedRequest(asset.url, asset.hash));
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
    // only as it was published: its hash is checked every time (cheap: measured in D28).
    const url = shouldServeIndexHtml ? new URL('index.html', baseUrl).href : event.request.url;
    const hash = offlineHashes.get(url);
    if (hash === undefined) {
        return fetch(event.request);
    }

    const cache = await caches.open(cacheName);
    const response = await asPublished(await cache.match(url), url, hash) ?? await fetchAgain(cache, url, hash);
    return event.request.mode === 'navigate' ? withSecurityHeaders(response) : response;
}

// The file as published, if the cached body is the published one, or null (missing, altered or unreadable). Only
// the checked body is served: its status and content type are the worker's own, since a script could have put any
// headers (a redirect, another type) beside a published body.
async function asPublished(response, url, hash) {
    let body;
    try {
        body = response ? await response.arrayBuffer() : null;
    } catch {
        body = null; // the entry can't be read: fetch it again
    }

    if (body === null) {
        return null;
    }

    const digest = new Uint8Array(await crypto.subtle.digest('SHA-256', body));
    const actual = `sha256-${btoa(String.fromCharCode(...digest))}`;
    return actual === hash ? new Response(body, { status: 200, headers: { 'Content-Type': contentType(url), ...proxyHeaders } }) : null;
}

// What the reverse proxy adds to every response (deploy/Caddyfile), which a response the worker builds would lack.
const proxyHeaders = {
    'X-Content-Type-Options': 'nosniff',
    'Referrer-Policy': 'no-referrer',
};

function contentType(url) {
    const path = new URL(url).pathname;
    return contentTypes[path.slice(path.lastIndexOf('.')).toLowerCase()] ?? 'application/octet-stream'; // .dat, .blat, .pdb, .dll
}

// A missing or altered file, fetched again and kept: the browser checks it against the published hash, so offline,
// or with anything else in its place, the request fails rather than serving what was in the cache.
async function fetchAgain(cache, url, hash) {
    const response = await fetch(publishedRequest(url, hash));
    if (response.ok) {
        try {
            await cache.put(url, response.clone());
        } catch {
            // Not kept (storage full, say): served anyway, and fetched again next time.
        }
    }

    return response;
}

// A request for a published file: checked by the browser against its hash, and revalidated with the server.
function publishedRequest(url, hash) {
    return new Request(url, { integrity: hash, cache: 'no-cache' });
}

// A page the worker builds from its cache has no headers of its own, so it gets the API's browser security headers here
// (SecurityHeaders.cs; a test keeps these the same); a page it fetched again gets them too.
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
