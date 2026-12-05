// Page hooks for NotePage.razor, which owns the save and the mode.
// - A browser can't await a flush while a tab closes, but it does fire visibilitychange -> hidden (tab switch, minimise,
//   mobile app switch, and usually just before unload), so the page saves whatever is still in a debounce window then.
// - Ctrl/Cmd+E switches between Reading and Source.

const listeners = new Map();

export function attach(dotNetRef) {
    // Best effort in both: the component may already be gone.
    const invoke = method => dotNetRef.invokeMethodAsync(method).catch(() => { });

    const onVisibility = () => {
        if (document.visibilityState === 'hidden') {
            invoke('FlushPendingAsync');
        }
    };
    const onKey = event => {
        if (!(event.ctrlKey || event.metaKey) || event.altKey || event.shiftKey || event.key.toLowerCase() !== 'e') {
            return;
        }

        // Prevented even where nothing toggles, so the browser's own Ctrl+E (search) never fires on a note page.
        event.preventDefault();
        if (!event.repeat && !document.querySelector('dialog[open]')) {
            invoke('ToggleModeFromShortcutAsync');
        }
    };
    listeners.set(dotNetRef, { onVisibility, onKey });
    document.addEventListener('visibilitychange', onVisibility);
    document.addEventListener('keydown', onKey);
}

export function detach(dotNetRef) {
    const entry = listeners.get(dotNetRef);
    if (entry) {
        document.removeEventListener('visibilitychange', entry.onVisibility);
        document.removeEventListener('keydown', entry.onKey);
        listeners.delete(dotNetRef);
    }
}
