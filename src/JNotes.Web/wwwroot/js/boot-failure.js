// Classic script (not a module): App.razor loads it up front for the WebAssembly pages so it is already in the page if the
// server later becomes unreachable. The WASM host calls it when GET /api/session can't be loaded, turning the
// "Loading JNotes…" placeholder into a message with a Retry button. DOM APIs only, no innerHTML.
window.jnotesBoot = {
    showSessionLoadFailure() {
        const boot = document.querySelector('.jn-boot');
        if (!boot) {
            return;
        }

        boot.setAttribute('role', 'alert');
        boot.textContent = "JNotes couldn't reach the server. ";

        const retry = document.createElement('button');
        retry.type = 'button';
        retry.className = 'jn-boot-retry';
        retry.textContent = 'Retry';
        retry.addEventListener('click', () => location.reload());
        boot.appendChild(retry);
    },
};
