// Classic script (not a module): App.razor loads it for the interactive pages. Keeps MainLayout's workspace (sidebars,
// open folders, tabs) in this browser's localStorage, one key per user, turns Ctrl/Cmd+click and middle-click on a
// note link into a tab, and measures and scrolls the tab strip. The page tab (every page that isn't a note) is a tab like
// the others here: it counts as one, and a middle-click closes it like any tab, if it has a close button. Storage may be
// unavailable or full: that only means "not saved". Nothing is ever logged.
(function () {
    const keyPrefix = 'jnotes.workspace.v1.';
    const userIdPattern = /^[0-9a-f-]{36}$/i;
    // Base-relative.
    const notePath = /^notes\/([0-9a-f-]{36})(\/edit)?\/?$/i;
    // Below this the tab strip is hidden (shell.css), so modified clicks stay the browser's.
    const narrow = window.matchMedia('(max-width: 900px)');

    // The last user the layout loaded or saved, whose key Sign out removes.
    let userId = null;
    // MainLayout's .NET reference, by a key it chooses (as in theme.js). One layout at a time.
    let watcher = null;

    // The page tab is first in the DOM, so on a page that isn't a note it wins over the remembered note tab.
    function scrollToActiveTab() {
        document.querySelector('.jn-tabs .jn-tab-selected, .jn-tabs .jn-tab-remembered')
            ?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
    }

    // The strip narrows when a page brings in its right sidebar, usually after the layout asked for the active tab. Only
    // the width counts: a scrollbar appearing under a new tab must not scroll away from it.
    let observedStrip = null;
    let observedWidth = null;
    const stripResized = new ResizeObserver(([entry]) => {
        if (entry.contentRect.width !== observedWidth) {
            observedWidth = entry.contentRect.width;
            scrollToActiveTab();
        }
    });

    // How many tabs fit in the strip as it is, at their narrowest (the style sheet's min-width), or null if that can't be
    // told: no tab yet, or the strip is hidden (below 900px).
    function tabCapacity() {
        const strip = document.querySelector('.jn-shell .jn-tabs');
        const tab = strip?.querySelector('.jn-tab');
        if (!tab || strip.clientWidth === 0) {
            return null;
        }

        const capacity = Math.floor(strip.clientWidth / parseFloat(getComputedStyle(tab).minWidth));
        return Number.isFinite(capacity) && capacity > 0 ? capacity : null;
    }

    // The capacity when a link was last clicked, which is before the page it leads to (and its right sidebar) can have
    // rendered, for the tab that navigation may add. undefined: none. Dropped by Back and Forward, which aren't clicks.
    let clickedCapacity;
    document.addEventListener('click', event => {
        if (event.target.closest?.('a[href]')) {
            clickedCapacity = tabCapacity();
        }
    }, true);
    window.addEventListener('popstate', () => { clickedCapacity = undefined; });

    window.jnotesWorkspace = {
        load(id) {
            if (!userIdPattern.test(id)) {
                return null;
            }

            userId = id;
            try {
                return window.localStorage.getItem(keyPrefix + id);
            } catch {
                return null;
            }
        },

        save(id, json) {
            if (!userIdPattern.test(id)) {
                return false;
            }

            userId = id;
            try {
                window.localStorage.setItem(keyPrefix + id, json);
                return true;
            } catch {
                return false;
            }
        },

        watch(key, dotNetRef) {
            watcher = { key, ref: dotNetRef };
        },

        unwatch(key) {
            if (watcher?.key === key) {
                watcher = null;
            }
        },

        // For a tab a navigation added: the capacity at the click, else the strip's now. Asked for once.
        navigationCapacity() {
            const capacity = clickedCapacity === undefined ? tabCapacity() : clickedCapacity;
            clickedCapacity = undefined;
            return capacity;
        },

        // After a tab was closed from the keyboard: the close button now at this position, else (no close button there,
        // e.g. only the page tab is left) the page heading.
        focusCloseButton(index) {
            const button = document.querySelectorAll('.jn-tabs .jn-tab-close')[index];
            if (button) {
                button.focus();
            } else {
                window.jnotesUi?.focusHeading();
            }
        },

        // New tabs are at the right end.
        revealNewTab() {
            document.querySelector('.jn-tabs .jn-tab:last-child')?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
        },

        revealActiveTab() {
            const strip = document.querySelector('.jn-tabs');
            if (strip !== observedStrip) {
                stripResized.disconnect();
                observedStrip = strip;
                observedWidth = null;
                if (strip) {
                    stripResized.observe(strip);
                }
            }

            scrollToActiveTab();
        },
    };

    // ---- Sign out forgets the workspace ----

    // Only the Sign out form (AccountMenu, both instances): a lost session or cleared cookies keep it.
    document.addEventListener('submit', event => {
        const form = event.target;
        if (event.defaultPrevented || !userId || !(form instanceof HTMLFormElement)) {
            return;
        }

        const action = new URL(form.getAttribute('action') ?? '', document.baseURI);
        if (action.href !== new URL('logout', document.baseURI).href) {
            return;
        }

        try {
            window.localStorage.removeItem(keyPrefix + userId);
        } catch {
            // Nothing could have been stored either.
        }
    });

    // ---- Note links open tabs; a middle-click closes one ----

    function listening() {
        return watcher !== null && !narrow.matches;
    }

    // An in-app link to a note, outside the tab strip; anything else is left to the browser.
    function noteLink(target) {
        const a = target.closest?.('a[href]');
        if (!a || !a.closest('.jn-shell') || a.closest('.jn-tabs') || a.hasAttribute('target')) {
            return null;
        }

        const base = new URL(document.baseURI);
        let url;
        try {
            url = new URL(a.getAttribute('href'), base);
        } catch {
            return null; // not a URL at all (a hand-written link in a note)
        }

        if (url.origin !== base.origin || !url.pathname.startsWith(base.pathname)) {
            return null;
        }

        const match = notePath.exec(url.pathname.slice(base.pathname.length));
        if (!match) {
            return null;
        }

        return { id: match[1], edit: !!match[2], hint: (a.title || a.textContent || '').trim().slice(0, 200) };
    }

    function openInNewTab(link) {
        // Best effort: the component may already be gone.
        watcher.ref.invokeMethodAsync('OpenNoteInNewTab', link.id, link.edit, link.hint, tabCapacity()).catch(() => { });
    }

    // Shift (a browser tab or window) and Alt (download) stay the browser's.
    document.addEventListener('click', event => {
        if (event.defaultPrevented || event.button !== 0 || !(event.ctrlKey || event.metaKey) || event.shiftKey || event.altKey
            || !listening()) {
            return;
        }

        const link = noteLink(event.target);
        if (link) {
            event.preventDefault();
            openInNewTab(link);
        }
    });

    document.addEventListener('auxclick', event => {
        if (event.defaultPrevented || event.button !== 1 || !listening()) {
            return;
        }

        const tab = event.target.closest?.('.jn-shell .jn-tab');
        if (tab) {
            event.preventDefault();
            // Not .click(), whose detail of 0 reads as a keyboard close and would move the focus into the strip.
            tab.querySelector('.jn-tab-close')?.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, detail: 1 }));
            return;
        }

        const link = noteLink(event.target);
        if (link) {
            event.preventDefault();
            openInNewTab(link);
        }
    });

    // Stops the middle button's autoscroll.
    document.addEventListener('mousedown', event => {
        if (event.button === 1 && listening() && (event.target.closest?.('.jn-shell .jn-tab') || noteLink(event.target))) {
            event.preventDefault();
        }
    });
})();
