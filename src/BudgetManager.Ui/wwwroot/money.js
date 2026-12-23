// Keeps an amount field's caret where it was while the field tidies what was typed (#91: MoneyField). Transport only:
// what the field shows is decided in C# (MoneyText, tested); this puts that text in the field and the caret after as
// many digits as were before it when typing, so a digit fixed mid-number doesn't send the next ones to the end. The
// browser tests run it (tests/BudgetManager.Browser.Tests, D31).

const counted = /[0-9,-]/;

// How many of the tidy text's minus, digits and comma come before the caret, from what was typed before it: a minus
// before the digits stays when the field takes one, zeros in front are dropped (only the "0" of "0" or "0,5" stays), a second
// comma is dropped, and so are cents past two.
function keptBefore(typed, text) {
    let whole = 0, cents = 0, zero = false, comma = false;
    const minus = /^[^0-9]*[-−]/.test(typed) && text.startsWith('-') ? 1 : 0; // a minus before the digits is the sign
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

    const shownZero = whole === 0 && (zero || comma) && text.slice(minus).startsWith('0') ? 1 : 0;
    return minus + whole + shownZero + (comma ? 1 + Math.min(cents, 2) : 0);
}

// Notes, as each key is typed, what is before the caret (this runs before the app reads the input).
export function track(input) {
    input.addEventListener('input', () => {
        input.moneyBefore = input.value.slice(0, input.selectionStart ?? input.value.length);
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
}
