// The look chosen on this device (#212): light, dark, or as the device is set (nothing kept). In both apps' pages, a plain
// script in their <head>, so the page never shows in the other theme first; ShownTheme (C#) asks it afterwards. The
// browser tests run it (tests/Teddy.Browser.Tests, D31).
// It sets the page's color-scheme, which budget.css's light-dark() colours follow, and the browser's own bar (the
// page's theme-color tags, one for each setting of the device).
(() => {
    const key = 'teddy-theme'; // not one of memory.js's names: signing out forgets those, and this stays with the device
    const bars = [...document.querySelectorAll('meta[name="theme-color"]')].map(tag => ({ tag, color: tag.content }));
    let chosen = null; // kept here too: a browser that doesn't store anything still changes until it is reloaded

    const known = theme => theme === 'light' || theme === 'dark' ? theme : null;

    const show = () => {
        document.documentElement.style.colorScheme = chosen ?? '';
        const bar = bars.find(b => chosen !== null && b.tag.media.includes(chosen));
        for (const { tag, color } of bars) {
            tag.content = bar?.color ?? color;
        }
    };

    try {
        chosen = known(localStorage.getItem(key));
    } catch {
        // Storage turned off: as the device is set.
    }

    show();

    window.teddyTheme = {
        chosen: () => chosen,
        choose(theme) {
            chosen = known(theme);
            show();
            try {
                if (chosen === null) {
                    localStorage.removeItem(key);
                } else {
                    localStorage.setItem(key, chosen);
                }
            } catch {
                // Not kept: it lasts until the page is reloaded.
            }
        },
    };
})();
