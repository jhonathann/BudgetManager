// The device's session in this browser (D15). Its device token is in an HttpOnly cookie that no script can
// read; this file only sends the requests that use it, because every tab shares that cookie:
// - one tab at a time pairs, signs in or signs out (a Web Locks lock, held until the response is in), and
// - the access token a tab gets is shared with the other tabs, so they don't each sign in.
// Two tabs signing in at once could otherwise leave a replaced token in the cookie, which revokes the device.
//
// It is transport only: requests and responses pass through as JSON text, and DeviceSession (C#, tested)
// reads them. AppTransport (C#) does the same for the Android app: change both, and both their tests. The browser tests run it (tests/BudgetManager.Browser.Tests, D31); keep it this small.

const lockName = 'budget-device';
const channel = new BroadcastChannel('budget-session');
const timeout = 15_000;     // a stalled request gives up, releasing the lock; a lost sign-in is harmless (D15)
const renewBefore = 60_000; // an access token with less than a minute left is renewed

let shared = null; // { body (the sign-in response), deadline (this browser's clock, ms) }, from any tab

channel.addEventListener('message', event => {
    if (event.data?.type === 'signed-in') {
        shared = event.data.session;
    } else if (event.data?.type === 'signed-out') {
        shared = null;
    }
});

async function send(url, options) {
    try {
        const response = await fetch(url, { credentials: 'same-origin', signal: AbortSignal.timeout(timeout), ...options });
        return { status: response.status, body: await response.text(), date: response.headers.get('Date') };
    } catch {
        return { status: 0, body: null, date: null }; // offline, timed out, or the server is unreachable
    }
}

const postJson = (url, json) => send(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: json });

/**
 * When the access token stops being accepted, by this browser's clock: its lifetime as the server counts it
 * (expiresAt minus the response's Date), from now. Comparing the server's expiresAt with this browser's clock
 * directly would break on a device whose clock is off. Null if the response isn't a sign-in (a captive portal).
 */
function deadline(result) {
    try {
        const expiresAt = Date.parse(JSON.parse(result.body).expiresAt);
        const issuedAt = result.date === null ? Date.now() : Date.parse(result.date);
        return Number.isNaN(expiresAt) || Number.isNaN(issuedAt) ? null : Date.now() + (expiresAt - issuedAt);
    } catch {
        return null;
    }
}

async function signInLocked() {
    if (shared !== null && shared.deadline - Date.now() > renewBefore) {
        return { status: 200, body: shared.body };
    }

    const result = await postJson('/api/auth/token', '{}');
    if (result.status === 401) {
        shared = null;
        channel.postMessage({ type: 'signed-out' }); // the device is no longer paired: every tab shows pairing
        return { status: 401, body: result.body };
    }

    if (result.status !== 200) {
        return { status: result.status, body: result.body };
    }

    const until = deadline(result);
    if (until === null) {
        return { status: 0, body: null };
    }

    shared = { body: result.body, deadline: until };
    channel.postMessage({ type: 'signed-in', session: shared });
    return { status: 200, body: result.body };
}

/** Signs in with the device's cookie, or reuses a fresh access token from this or another tab. */
export function signIn() {
    return navigator.locks.request(lockName, signInLocked);
}

/**
 * Pairs this browser (requestJson: a RedeemPairingCodeRequest), then signs in, under the same lock. paired tells
 * whether the code was used, even if the sign-in after it failed. A browser already signed in doesn't pair again.
 */
export function pair(requestJson) {
    return navigator.locks.request(lockName, async () => {
        if (shared !== null && shared.deadline - Date.now() > renewBefore) {
            return { paired: true, status: 200, body: shared.body };
        }

        const redeemed = await postJson('/api/pairing/redeem', requestJson);
        if (redeemed.status !== 200) {
            return { paired: false, status: redeemed.status, body: redeemed.body };
        }

        shared = null;
        return { paired: true, ...await signInLocked() };
    });
}

/** Forgets the shared access token: the server refused it, so the next sign-in asks the server. */
export function forget() {
    shared = null;
}

/**
 * Signs this device out for good: the server revokes it and deletes the cookie. keepalive lets the request
 * finish if the tab closes right after. Returns the status: only 204 means signed out.
 */
export function signOut(accessToken) {
    return navigator.locks.request(lockName, async () => {
        const result = await send('/api/auth/sign-out', {
            method: 'POST',
            headers: { Authorization: `Bearer ${accessToken}` },
            keepalive: true,
        });
        if (result.status === 204) {
            shared = null;
            channel.postMessage({ type: 'signed-out' });
        }

        return result.status;
    });
}

const subscriptions = new Map();
let nextSubscription = 1;

/** Tells the app when another tab signs this device in or out. Returns a handle for unsubscribe. */
export function subscribe(session) {
    const listener = event => {
        if (event.data?.type === 'signed-out') {
            session.invokeMethodAsync('SignedOutElsewhere');
        } else if (event.data?.type === 'signed-in') {
            session.invokeMethodAsync('SignedInElsewhere');
        }
    };
    channel.addEventListener('message', listener);
    subscriptions.set(nextSubscription, listener);
    return nextSubscription++;
}

export function unsubscribe(handle) {
    channel.removeEventListener('message', subscriptions.get(handle));
    subscriptions.delete(handle);
}
