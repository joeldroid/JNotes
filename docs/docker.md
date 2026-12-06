# Running with Docker

The quickest way to run JNotes is the prebuilt image (`joeldroid/jnotes` on Docker Hub, `ghcr.io/joeldroid/jnotes` on the
GitHub Container Registry) with the minimal [`docker-compose.example.yml`](../docker-compose.example.yml), which starts JNotes
and PostgreSQL. It needs two files side by side, the compose file and a `.env`:

1. Save `docker-compose.example.yml` as `docker-compose.yml` and [`.env.example`](../.env.example) as `.env`.
2. Edit `.env` and set `POSTGRES_PASSWORD`. Compose refuses to start while it is empty; `openssl rand -hex 16` makes a good
   one. Set `TZ` too if you don't want UTC.
3. Optionally enable PDF export and/or auto-tagging by uncommenting their lines in `.env` (see
   [Optional services](#optional-services)).
4. Start it: `docker compose up -d`.

To build the image from source instead, run the project's own [`docker-compose.yml`](../docker-compose.yml) from a checkout:

```bash
docker compose up --build
```

That file also carries the OIDC settings, which the example leaves out. The optional PDF export and auto-tagging services are
in both files; see [Optional services](#optional-services) below. The README's [quick start](../README.md#quick-start) has the full steps.

The app listens on `http://localhost:8080`. Notes and the Data Protection keys are bind-mounted to
`./data` on the host (`./data/notes/<user-id>/*.md`, `./data/keys`) — edit note files there
directly with any editor and they'll be picked up next time the app starts (or via Administration →
Rescan now while it's running). The **database is a named Docker volume** (`jnotes-pgdata`), not a
file under `./data` — deleting `./data` no longer resets accounts, and `docker compose down -v`
does.

> **Note on file permissions:** the container runs as its base image's non-root user (UID `1654`),
> and a bind mount replaces the `/data` ownership the image sets up. If `./data` doesn't exist yet,
> Docker Engine on Linux creates it owned by root, and the app fails with
> `Access to the path '/data/keys' is denied`. Give UID 1654 ownership before starting the container:
> `mkdir -p ./data && sudo chown -R 1654:1654 ./data` (or, less strictly, `chmod -R a+rwX ./data`).
> `chown` to your own user (`$(id -u)`) only helps if that happens to be UID 1654.

**Checking a deployment.** The notes UI is served as a WebAssembly bundle, and a published image that lost it (see the
Dockerfile's note about `--no-restore`) still answers a plain health check while the UI never starts (it stays on "Loading
JNotes…"). Check the compressed static assets, not just that the page returns 200:

```bash
for f in blazor.web.js dotnet.js; do
  curl -sI -H "Accept-Encoding: br" "http://localhost:8080/_framework/$f" | grep -i -E "^HTTP|content-encoding"
done
```

Each should answer `200` with `content-encoding: br` (gzip if the client doesn't offer Brotli), and the same holds for the
`.wasm` files referenced from the page. The first visit downloads the runtime (several MB); later visits come from the browser cache.

## Optional services

Both services are in `docker-compose.example.yml` (and the project's `docker-compose.yml`) behind compose profiles, so they only start if you enable them in `.env`: uncomment the matching lines in your `.env` (`COMPOSE_PROFILES` plus `GOTENBERG_URL` and/or `OLLAMA_URL`; for both features set `COMPOSE_PROFILES=pdf,ollama` once) and run `docker compose up -d` again.

- [PDF export](pdf-export.md) — adds a Gotenberg container.
- [Auto-tagging with Ollama](auto-tagging.md) — adds (or points at) an Ollama server.
