// Keeps an amount field's caret where it was while the field tidies what was typed (#91: MoneyField). Transport only:
// what the field shows is decided in C# (MoneyText, tested); this puts that text in the field and the caret after as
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

const counted = /[0-9,+−×÷-]/;
const operators = /[+\-−*×/÷]/;

// How many of the tidy text's minus, digits, commas and operators (#224) come before the caret, from what was typed
// before it: the minus leads the text when the amount has one, so it is before the caret once anything is; an operator
// counts after an amount, once (of two in a row, the last stays); and each amount's as below.
function keptBefore(typed, text) {
    const amounts = [''];
    for (const c of typed) {
        if (!operators.test(c)) {
            amounts[amounts.length - 1] += c;
        } else if (/[0-9,]/.test(amounts[amounts.length - 1])) {
            amounts.push('');
        }
    }

    const minus = typed.length > 0 && text.startsWith('-') ? 1 : 0;
    const shown = text.slice(text.startsWith('-') ? 1 : 0).split(/ [+−×÷] ?/);
    return amounts.reduce((kept, amount, i) => kept + keptOfAmount(amount, shown[i] ?? ''), minus + amounts.length - 1);
}

// The same for one amount: zeros in front are dropped (only the "0" of "0" or "0,5" stays), a second comma is dropped,
// and so are cents past two.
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
    return whole + shownZero + (comma ? 1 + Math.min(cents, 2) : 0);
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
        input.moneyBefore = input.value.slice(0, input.selectionStart ?? input.value.length);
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
    if (input.value !== text) {
        input.value = text;
    }

    const typed = input.moneyBefore;
    if (typed === undefined || document.activeElement !== input) {
        return;
    }

    const before = keptBefore(typed, text);
    let at = 0;
    for (let seen = 0; at < text.length && seen < before; at++) {
        if (counted.test(text[at])) {
            seen++;
        }
    }

    input.setSelectionRange(at, at);
    input.moneyCaret = { text, at };
}

// An operator's button (#224): typed where the caret is, as a key would, so the app reads it as any keystroke.
export function insert(input, operator) {
    input.focus();
    input.setRangeText(operator, input.selectionStart, input.selectionEnd, 'end');
    input.dispatchEvent(new Event('input', { bubbles: true }));
}

// After the «−» beside a field that takes a sign, or the calculator: the field again, its tidy text with the caret at the end, so typing goes
// on where it was (the tap moved the focus to the button; on a phone the keypad comes back).
export function focusEnd(input, text) {
    input.moneyCaret = undefined; // the caret is put at the end now, not where the last keystroke left it
    input.value = text;
    input.focus();
    input.setSelectionRange(text.length, text.length);
}
