// Keeps an amount field's caret where it was while the field tidies what was typed (#91: MoneyField). Transport only:
// what the field shows is decided in C# (MoneySum, tested); this puts that text in the field and the caret after as
// many digits as were before it when typing, so a digit fixed mid-number doesn't send the next ones to the end. The
// browser tests run it (tests/Teddy.Browser.Tests, D31).
//
// MudTextField's own render can land after the caret is placed (under load: Blazor writes the raw keystroke, then the
// tidy text again), and writing a different text into a field moves its caret to the end. Blazor writes an input's text
// through its value property, so a value property on the field itself sees every write: the field remembers where the
// caret goes for the text last shown, and puts it back when that text is written again while it has the focus, until
// the person takes the caret (a key, a tap, a keystroke's input). A move with neither (dragging Android's caret handle)
// isn't seen: a write landing in that moment puts the caret back where it was, accepted as the window is that short.
// Recheck this after a Blazor or MudBlazor update.

const typedOperators = /[+\-−*×/÷]/g;
const operators = /[+−×÷]/g; // as the tidy text has them (its "-" is the sign)

// Where the caret goes in the tidy text, from what was typed before and after it. Whole amounts before the caret stay
// before it, so only the operators (#224) and the amount it is in count. What is after the caret was in the field already,
// so its operators are the text's last ones, but for one that the operator just typed took the place of. It counts on how
// MoneySum.Split keeps the operators: they change together.
function caretIn(text, before, after) {
    const count = (s, kind) => s.match(kind)?.length ?? 0;
    const signed = text.startsWith('-');
    const kept = count(text, operators), later = count(after, operators);
    const replaced = /[+\-−*×/÷]$/.test(before) && /^ *[+−×÷]/.test(after)
        && kept < count(before, typedOperators) - (signed ? 1 : 0) + later;

    let at = signed && before.length > 0 ? 1 : 0; // after the sign, once anything is before the caret
    for (const operator of [...text.matchAll(operators)].slice(0, Math.max(kept - later + (replaced ? 1 : 0), 0))) {
        at = operator.index + 1;
    }

    let left = keptOfAmount(before.split(typedOperators).pop(), text.slice(at).split(operators)[0].trim());
    for (; at < text.length && left > 0; at++) {
        if (/[0-9,]/.test(text[at])) {
            left--;
        }
    }

    return at;
}

// How many of an amount's digits and comma, as it shows, come from what was typed of it before the caret: zeros in front
// are dropped (only the "0" of "0" or "0,5" stays), a second comma is dropped, and so are cents past two and whole digits
// past the most MoneyText keeps (those shown).
function keptOfAmount(typed, text) {
    let whole = 0, cents = 0, zero = false, comma = false;
    for (const c of typed) {
        if (c === ',') {
            comma = true;
        } else if (c >= '0' && c <= '9') {
            if (comma) {
                cents++;
            } else if (c !== '0' || whole > 0) {
                whole++;
            } else {
                zero = true;
            }
        }
    }

    const shownZero = whole === 0 && (zero || comma) && text.startsWith('0') ? 1 : 0;
    const shownWhole = text.split(',')[0].replace(/\D/g, '').length;
    return Math.min(whole, shownWhole) + shownZero + (comma ? 1 + Math.min(cents, 2) : 0);
}

const valueProperty = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value');

// Notes, as each key is typed, what is before the caret (this runs before the app reads the input), and keeps the caret
// where it was put when the tidy text is written again (above).
export function track(input) {
    const theirs = () => {
        input.moneyCaret = undefined; // the person moves the caret or types: it is theirs again
    };
    input.addEventListener('keydown', theirs);
    input.addEventListener('pointerdown', theirs);
    input.addEventListener('input', () => {
        theirs(); // (a paste or a drop has no key)
        const typed = input.value;
        input.moneyBefore = typed.slice(0, input.selectionStart ?? typed.length);
        input.moneyTyped = typed;
        // MudTextField doesn't tell the app of a keystroke that gives the same text as the last one, when that one changed
        // nothing («a» or «+» typed twice): this one changes nothing either. Once the app has read the event, or it would
        // read the tidy text.
        const unchanged = input.moneyUnchanged;
        if (unchanged?.typed === typed) {
            setTimeout(() => {
                if (input.value === typed) {
                    showUnchanged(input, unchanged.text, typed);
                }
            });
        }
    });
    Object.defineProperty(input, 'value', {
        configurable: true,
        get() {
            return valueProperty.get.call(this);
        },
        set(value) {
            valueProperty.set.call(this, value);
            const caret = this.moneyCaret;
            if (caret !== undefined && value === caret.text && document.activeElement === this) {
                this.setSelectionRange(caret.at, caret.at);
            }
        },
    });
}


// Shows the tidy text (even when it reads as before: "1.234a" becomes "1.234"), the caret after the same digits.
export function show(input, text) {
    input.moneyUnchanged = undefined;
    if (input.value !== text) {
        input.value = text;
    }

    const before = input.moneyBefore;
    if (before === undefined || document.activeElement !== input) {
        return;
    }

    const at = caretIn(text, before, input.moneyTyped.slice(before.length));
    input.setSelectionRange(at, at);
    input.moneyCaret = { text, at };
}

// The same after a keystroke that left the tidy text as it was: typed again, the app won't hear of it (track).
// What was typed comes with the answer: more may have been typed since (the Android app can answer late).
export function showUnchanged(input, text, typed) {
    show(input, text);
    input.moneyUnchanged = { typed, text };
}

// An operator's button (#224): typed where the caret is, as a key would, so the app reads it as any keystroke.
export function insert(input, operator) {
    input.focus();
    input.setRangeText(operator, input.selectionStart, input.selectionEnd, 'end');
    input.dispatchEvent(new Event('input', { bubbles: true }));
}

// Whether the field still is where typing goes: left with the whole app or window, it is, and its sum stays (#224).
export function isActive(input) {
    return document.activeElement === input;
}

// After the calculator's tap (#224): the field again, with the caret where it is if it never lost the focus.
export function keepFocus(input, text) {
    if (!isActive(input)) {
        focusEnd(input, text);
    }
}

// After the «−» beside a field that takes a sign: the field again, its tidy text with the caret at the end, so typing
// goes on where it was (the tap moved the focus to the button; on a phone the keypad comes back).
export function focusEnd(input, text) {
    input.moneyCaret = undefined; // the caret is put at the end now, not where the last keystroke left it
    input.value = text;
    input.focus();
    input.setSelectionRange(text.length, text.length);
}
