// Classic script, first in <head> (App.razor), so <html data-theme> is right before anything is painted. The server
// renders the user's choice into data-theme-pref (system / light / dark); data-theme (dark / light) is what the colour
// tokens and mermaid-preview.js read. Both attributes are on <html>, outside every Blazor root.
(function () {
    const root = document.documentElement;
    const prefersDark = window.matchMedia('(prefers-color-scheme: dark)');

    function resolve(pref) {
        if (pref === 'light' || pref === 'dark') {
            return pref;
        }

        return prefersDark.matches ? 'dark' : 'light';
    }

    // MainLayout's .NET references (its theme button shows the theme in use), by a key it chooses: every interop call
    // hands over a new JS object for the same .NET reference, so the reference itself couldn't be removed again.
    const watchers = new Map();

    function apply(pref) {
        root.dataset.themePref = pref;
        root.dataset.theme = resolve(pref);
        for (const watcher of watchers.values()) {
            // Best effort: the component may already be gone.
            watcher.invokeMethodAsync('OnThemeChanged', root.dataset.theme).catch(() => { });
        }

        // My account's radios follow a change made elsewhere (the sidebar's button).
        for (const radio of document.querySelectorAll('input[type=radio][name=theme]')) {
            radio.checked = radio.value === pref;
        }
    }

    prefersDark.addEventListener('change', () => {
        if (root.dataset.themePref === 'system') {
            apply('system');
        }
    });

    // Enhanced navigation between the static pages (/login, /setup) patches <html> back to what the server rendered,
    // which can't know the operating system's setting. apply() leaves the two attributes consistent, so this doesn't loop.
    new MutationObserver(() => {
        if (root.dataset.theme !== resolve(root.dataset.themePref)) {
            apply(root.dataset.themePref || 'system');
        }
    }).observe(root, { attributeFilter: ['data-theme', 'data-theme-pref'] });

    window.jnotesTheme = {
        apply,
        resolved: () => root.dataset.theme,
        watch(key, dotNetRef) {
            watchers.set(key, dotNetRef);
            return root.dataset.theme;
        },
        unwatch(key) {
            watchers.delete(key);
        },
    };

    apply(root.dataset.themePref || 'system');
})();
