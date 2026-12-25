// The outbox in this browser (D6, #110): the new movements kept while the server couldn't be reached, as one text in
// IndexedDB. MovementOutbox (C#, tested) reads and writes that text; this file only keeps it, for every tab:
// - a change is one step under a lock every tab shares (Web Locks): the latest text read, handed to C#, and what C#
//   answers written, durably, before the lock goes, so two tabs never write over each other;
// - one tab at a time sends (another lock, not waited for: a tab that finds it taken tries again later);
// - a change that can't start within 10 seconds (another tab stuck holding the lock, a database that doesn't open)
//   fails, as a store that can't keep: the form still sends, so a stuck tab delays saving but never blocks it;
// - the first write asks the browser to keep this site's storage (persisted, not evicted when the disk is short).
// It is storage only (connection.js says when the connection is back). The browser tests run it (tests/BudgetManager.Browser.Tests, D31); keep it this small.

const databaseName = 'budget-outbox';
const storeName = 'outbox';
const key = 'queue';
const changeLock = 'budget-outbox';
const sendLock = 'budget-outbox-send';
const wait = 10_000; // for the change lock, and for the database to open

let persistAsked = false;

let database = null; // a promise of the open database, shared by this tab's calls

function open() {
    database ??= new Promise((resolve, reject) => {
        let late = false;
        const timer = setTimeout(() => {
            late = true;
            reject(new Error('The outbox did not open in time.'));
        }, wait);
        const request = indexedDB.open(databaseName, 1);
        request.onupgradeneeded = () => request.result.createObjectStore(storeName);
        request.onsuccess = () => {
            clearTimeout(timer);
            const db = request.result;
            if (late) {
                db.close(); // given up on: the next change opens it again
                return;
            }

            db.onversionchange = () => { db.close(); database = null; }; // a newer version elsewhere: let it upgrade
            db.onclose = () => { database = null; };                   // closed by the browser: open again next time
            resolve(db);
        };
        request.onerror = () => {
            clearTimeout(timer);
            reject(request.error);
        };
        request.onblocked = () => {
            late = true; // if it opens after all, it is closed
            clearTimeout(timer);
            reject(new Error('The outbox is open in an older version elsewhere.'));
        };
    }).catch(error => {
        database = null;
        throw error;
    });
    return database;
}

// One request in its own transaction: resolved once the transaction is done (written, for a write).
async function run(mode, use) {
    const db = await open();
    return new Promise((resolve, reject) => {
        const transaction = db.transaction(storeName, mode, { durability: 'strict' });
        const request = use(transaction.objectStore(storeName));
        transaction.oncomplete = () => resolve(request.result);
        transaction.onerror = () => reject(transaction.error);
        transaction.onabort = () => reject(transaction.error ?? new Error('The outbox write was aborted.'));
    });
}

/**
 * Changes the queue in one step, under the lock every tab shares: change (C#) gets the latest text (null: none yet)
 * and answers the text to write (null: nothing). Returns the text as it then stands.
 */
export function change(changer) {
    const giveUp = new AbortController(); // not AbortSignal.timeout: Safari has Web Locks from 15.4, that from 16
    const timer = setTimeout(() => giveUp.abort(), wait);
    return navigator.locks.request(changeLock, { signal: giveUp.signal }, async () => {
        clearTimeout(timer);
        const latest = (await run('readonly', store => store.get(key))) ?? null;
        const next = await changer.invokeMethodAsync('Change', latest);
        if (next === null) {
            return latest;
        }

        await run('readwrite', store => store.put(next, key));
        keep();
        return next;
    });
}

/** Runs send (C#) holding the turn to send, if no other tab holds it; false, not run, if one does. */
export function trySendTurn(sender) {
    return navigator.locks.request(sendLock, { ifAvailable: true }, async lock => {
        if (lock === null) {
            return false;
        }

        await sender.invokeMethodAsync('Send');
        return true;
    });
}

// Asks once that this site's storage be kept: the browser decides (Chrome without asking; an installed app gets it).
function keep() {
    if (!persistAsked) {
        persistAsked = true;
        navigator.storage?.persist?.().catch(() => { });
    }
}
