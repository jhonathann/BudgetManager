// The device's session in this browser (D15). Its device token is in an HttpOnly cookie that no script can
// read; this file only runs the requests that use it, because every tab shares that cookie:
// - one tab at a time pairs or signs in (a Web Locks lock, held until the response is in), and
// - the access token a tab gets is shared with the other tabs, so they don't each sign in.
// Two tabs signing in at once could otherwise leave a replaced token in the cookie, which revokes the device.

const lockName = 'budget-device';
const channel = new BroadcastChannel('budget-session');
const fresh = 60_000; // an access token with less than a minute left is renewed

let shared = null; // { accessToken, expiresAt (ms) }, from this tab or another

channel.addEventListener('message', event => {
    if (event.data?.type === 'signed-in') {
        shared = event.data.session;
    } else if (event.data?.type === 'signed-out') {
        shared = null;
    }
});

async function post(url, body, headers = {}) {
    try {
        const response = await fetch(url, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', ...headers },
            body: JSON.stringify(body),
            credentials: 'same-origin',
        });
        return { status: response.status, body: await response.text() };
    } catch {
        return { status: 0, body: '' }; // offline, or the server is unreachable
    }
}

function title(body) {
    try {
        return JSON.parse(body).title ?? null;
    } catch {
        return null;
    }
}

async function signInLocked() {
    if (shared !== null && shared.expiresAt - Date.now() > fresh) {
        return { status: 200, accessToken: shared.accessToken, expiresAt: new Date(shared.expiresAt).toISOString() };
    }

    const result = await post('/api/auth/token', {});
    if (result.status !== 200) {
        return { status: result.status, title: title(result.body) };
    }

    const session = JSON.parse(result.body);
    shared = { accessToken: session.accessToken, expiresAt: Date.parse(session.expiresAt) };
    channel.postMessage({ type: 'signed-in', session: shared });
    return { status: 200, accessToken: session.accessToken, expiresAt: session.expiresAt };
}

/** Signs in with the device's cookie, or reuses a fresh access token another tab got. */
export function signIn() {
    return navigator.locks.request(lockName, signInLocked);
}

/** Pairs this browser with a code, then signs in, under the same lock. */
export function pair(code, deviceName) {
    return navigator.locks.request(lockName, async () => {
        const result = await post('/api/pairing/redeem', { code, deviceName, platform: 'web' });
        if (result.status !== 200) {
            return { status: result.status, title: title(result.body) };
        }

        shared = null;
        return signInLocked();
    });
}

/**
 * Signs this device out for good: the server revokes it and deletes the cookie. keepalive lets the request
 * finish if the tab closes right after. Returns the status: only 204 means signed out.
 */
export async function signOut(accessToken) {
    try {
        const response = await fetch('/api/auth/sign-out', {
            method: 'POST',
            headers: { Authorization: `Bearer ${accessToken}` },
            credentials: 'same-origin',
            keepalive: true,
        });
        if (response.status === 204) {
            shared = null;
            channel.postMessage({ type: 'signed-out' });
        }

        return response.status;
    } catch {
        return 0;
    }
}

/** Tells the app when another tab signed this device out. */
export function onSignedOutElsewhere(session) {
    channel.addEventListener('message', event => {
        if (event.data?.type === 'signed-out') {
            session.invokeMethodAsync('SignedOutElsewhere');
        }
    });
}
