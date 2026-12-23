// Keeps an amount field's caret where it was while the field tidies what was typed (#91: MoneyField). Transport only:
// what the field shows is decided in C# (MoneyText, tested); this puts that text in the field and the caret after as
// many digits as were before it when typing, so a digit fixed mid-number doesn't send the next ones to the end. The
// browser tests run it (tests/BudgetManager.Browser.Tests, D31).

const counted = /[0-9,]/;

function count(text) {
    let n = 0;
    for (const c of text) {
        if (counted.test(c)) {
            n++;
        }
    }

    return n;
}

// Notes, as each key is typed, how many digits are before the caret (this runs before the app reads the input).
export function track(input) {
    input.addEventListener('input', () => {
        input.moneyBefore = count(input.value.slice(0, input.selectionStart ?? input.value.length));
    });
}

// Shows the tidy text (even when it reads as before: "1.234a" becomes "1.234"), the caret after the same digits.
export function show(input, text) {
    if (input.value !== text) {
        input.value = text;
    }

    const before = input.moneyBefore;
    if (before === undefined || document.activeElement !== input) {
        return;
    }

    let at = 0;
    for (let seen = 0; at < text.length && seen < before; at++) {
        if (counted.test(text[at])) {
            seen++;
        }
    }

    input.setSelectionRange(at, at);
}
