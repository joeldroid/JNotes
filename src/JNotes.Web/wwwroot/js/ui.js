// Classic script (not a module): App.razor loads it for both interactive modes. The DOM behaviour behind the components
// in JNotes.Client/Components (Dialog, PopoverMenu, Combobox), copy buttons, and Escape for the layout's narrow-screen overlays.
// Listeners are delegated; the only per-element one is a dialog's close listener. Nothing here builds markup.
(function () {
    // dialog element -> { ref, listener }
    const dialogs = new WeakMap();

    window.jnotesUi = {
        showDialog(el, dotNetRef) {
            if (!el) {
                return;
            }

            el.returnValue = '';
            let entry = dialogs.get(el);
            if (!entry) {
                const listener = () => {
                    // A close event that arrives after the dialog was opened again belongs to the previous showing.
                    if (!el.open) {
                        dialogs.get(el)?.ref.invokeMethodAsync('OnNativeClose', el.returnValue);
                    }
                };
                entry = { ref: dotNetRef, listener };
                dialogs.set(el, entry);
                el.addEventListener('close', listener);
            }

            entry.ref = dotNetRef;
            if (!el.open) {
                el.showModal();
            }
        },

        closeDialog(el) {
            if (el?.open) {
                el.close();
            }
        },

        // Must run before the .NET reference is disposed: a late close event would call into a disposed object.
        detachDialog(el) {
            if (!el) {
                return;
            }

            const entry = dialogs.get(el);
            if (entry) {
                el.removeEventListener('close', entry.listener);
                dialogs.delete(el);
            }

            this.closeDialog(el);
        },

        // What Routes.razor's FocusOnNavigate does, repeated for MainLayout's late first render: on a full load the
        // router's own attempt comes before the shell, and so the page, exists.
        focusHeading() {
            const heading = document.querySelector('h1');
            if (heading) {
                if (!heading.hasAttribute('tabindex')) {
                    heading.tabIndex = -1;
                }

                heading.focus({ preventScroll: true });
            }
        },
    };

    // ---- Dialogs: a backdrop click closes ----

    // A click on the backdrop reaches the <dialog> itself, outside its box.
    function isOnBackdrop(event) {
        const el = event.target;
        if (!(el instanceof HTMLDialogElement) || !el.classList.contains('jn-dialog')) {
            return false;
        }

        const box = el.getBoundingClientRect();
        return event.clientX < box.left || event.clientX > box.right || event.clientY < box.top || event.clientY > box.bottom;
    }

    // Remembered from the press, so a drag that starts inside the dialog and ends outside it doesn't close it.
    let pressedOnBackdrop = false;
    // The skip link. Capture phase and stopped, so the router never sees a click on a "#" link; the page takes the focus.
    document.addEventListener('click', event => {
        if (event.target instanceof Element && event.target.closest('.jn-skip')) {
            event.preventDefault();
            event.stopPropagation();
            document.getElementById('jn-page')?.focus();
        }
    }, true);

    document.addEventListener('pointerdown', event => {
        pressedOnBackdrop = isOnBackdrop(event);
    });
    document.addEventListener('click', event => {
        if (pressedOnBackdrop && isOnBackdrop(event)) {
            event.target.close();
        }

        pressedOnBackdrop = false;
    });

    // ---- Copy buttons ----

    // A button with data-copy-target="<id>" copies that element's text (the one-time access token on the Connected agents
    // page). Delegated, like the rest. Where the clipboard API is unavailable (an insecure origin) the text is selected
    // instead, so Ctrl/Cmd+C finishes the job. "Copied" is a data attribute CSS reads, because Blazor owns the button's markup.
    document.addEventListener('click', async event => {
        const button = event.target.closest?.('[data-copy-target]');
        const source = button && document.getElementById(button.dataset.copyTarget);
        if (!source) {
            return;
        }

        const select = () => {
            const range = document.createRange();
            range.selectNodeContents(source);
            const selection = getSelection();
            selection.removeAllRanges();
            selection.addRange(range);
        };

        try {
            await navigator.clipboard.writeText(source.textContent);
        } catch {
            select();
            return;
        }

        button.dataset.copied = '';
        setTimeout(() => button.removeAttribute('data-copied'), 2000);
    });

    // ---- Menus: native popovers ----

    const menuItems = '[role=menuitem]:not([disabled])';

    function place(menu) {
        const invoker = document.querySelector(`[popovertarget="${CSS.escape(menu.id)}"]`);
        if (!invoker) {
            return;
        }

        const anchor = invoker.getBoundingClientRect();
        const width = menu.offsetWidth;
        const height = menu.offsetHeight;
        const edge = 4;
        let left;
        let top;
        if (menu.dataset.placement === 'right-end') {
            left = anchor.right + 8;
            top = anchor.bottom - height;
            if (left + width > window.innerWidth - edge) {
                left = anchor.left - width - 8;
            }
        } else {
            left = anchor.right - width;
            top = anchor.bottom + edge;
            if (top + height > window.innerHeight - edge) {
                top = anchor.top - height - edge;
            }
        }

        menu.style.left = `${Math.max(edge, Math.min(left, window.innerWidth - width - edge))}px`;
        menu.style.top = `${Math.max(edge, Math.min(top, window.innerHeight - height - edge))}px`;
    }

    // toggle doesn't bubble, hence the capture phase.
    document.addEventListener('toggle', event => {
        const menu = event.target;
        if (event.newState !== 'open' || !menu.matches?.('[popover].jn-menu')) {
            return;
        }

        place(menu);
        menu.querySelector(menuItems)?.focus();
    }, true);

    // Without this a link item navigates client-side and the menu stays open, because the layout survives.
    document.addEventListener('click', event => {
        const menu = event.target.closest?.('.jn-menu [role=menuitem]')?.closest('[popover]');
        if (menu?.matches(':popover-open')) {
            menu.hidePopover();
        }
    });

    function onMenuKey(event, menu) {
        if (event.key === 'Tab') {
            menu.hidePopover();
            return;
        }

        const items = Array.from(menu.querySelectorAll(menuItems));
        const current = items.indexOf(document.activeElement);
        let next;
        switch (event.key) {
            case 'ArrowDown':
                next = (current + 1) % items.length;
                break;
            case 'ArrowUp':
                next = current <= 0 ? items.length - 1 : current - 1;
                break;
            case 'Home':
                next = 0;
                break;
            case 'End':
                next = items.length - 1;
                break;
            default:
                return;
        }

        event.preventDefault();
        items[next]?.focus();
    }

    // ---- The layout's narrow-screen overlays: Escape closes them ----

    // Here, not as an @onkeydown on the layout, which would call into .NET (a round trip on /settings) for every key typed.
    // Only with an overlay open, by clicking MainLayout's scrim. The key itself is left alone, so a dialog, menu or
    // combobox still gets it.
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape') {
            document.querySelector('.jn-shell:is(.jn-m-left, .jn-m-right) > .jn-scrim')?.click();
        }
    });

    // ---- Comboboxes ----

    // Blazor can't decide preventDefault per key at event time, so it is done here; Combobox.razor still gets the keydown.
    function onComboboxKey(event, input) {
        if (input.getAttribute('aria-expanded') !== 'true') {
            return;
        }

        const takesKey = ['ArrowDown', 'ArrowUp', 'Enter', 'Escape'].includes(event.key)
            || (event.key === 'Tab' && !event.shiftKey && !!input.getAttribute('aria-activedescendant'));
        if (takesKey) {
            event.preventDefault();
        }
    }

    document.addEventListener('keydown', event => {
        const menu = event.target.closest?.('[popover].jn-menu');
        if (menu) {
            onMenuKey(event, menu);
        } else if (event.target.matches?.('input.jn-combobox-input')) {
            onComboboxKey(event, event.target);
        }
    });
})();
