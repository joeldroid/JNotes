# Running with Docker

The quickest way to run JNotes is the prebuilt image (`joeldroid/jnotes` on Docker Hub, `ghcr.io/joeldroid/jnotes` on the
GitHub Container Registry) with the minimal [`docker-compose.example.yml`](../docker-compose.example.yml), which starts JNotes
and PostgreSQL. Save it as `docker-compose.yml`, set a database password in a `.env` file next to it (compose refuses to
start without `POSTGRES_PASSWORD`) and start it:

```bash
echo "POSTGRES_PASSWORD=$(openssl rand -hex 16)" > .env
docker compose up -d
```

To build the image from source instead, run the project's own [`docker-compose.yml`](../docker-compose.yml) from a checkout:

```bash
docker compose up --build
```

That file also carries the optional settings the example leaves out (OIDC, PDF export, auto-tagging); see
[Optional services](#optional-services) below. The README's [quick start](../README.md#quick-start) has the full steps.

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

These services and their settings are in the project's `docker-compose.yml`, not in the minimal example; copy the parts you need into your compose file.

- [PDF export](pdf-export.md) — adds a Gotenberg container.
- [Auto-tagging with Ollama](auto-tagging.md) — adds (or points at) an Ollama server.
