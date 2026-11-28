// Page lifecycle hook for NoteEditor.razor. A browser can't await a flush while a tab closes, but it does fire
// visibilitychange -> hidden (tab switch, minimise, mobile app switch, and usually just before unload), so the editor
// saves whatever is still in a debounce window then. Loaded by NoteEditor.razor, which owns the save.

const listeners = new Map();

export function attach(dotNetRef) {
    const onChange = () => {
        if (document.visibilityState === 'hidden') {
            // Best effort: the component may already be gone.
            dotNetRef.invokeMethodAsync('FlushPendingAsync').catch(() => { });
        }
    };
    listeners.set(dotNetRef, onChange);
    document.addEventListener('visibilitychange', onChange);
}

export function detach(dotNetRef) {
    const onChange = listeners.get(dotNetRef);
    if (onChange) {
        document.removeEventListener('visibilitychange', onChange);
        listeners.delete(dotNetRef);
    }
}
