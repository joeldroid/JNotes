<p align="center">
  <img src="src/JNotes.Web/wwwroot/img/jnotes-logo-512.png" alt="JNotes logo" width="160" height="160">
</p>

<h1 align="center">JNotes</h1>

<p align="center">
  <strong>A self-hosted, multi-user note-taking app. Your notes stay plain markdown files you own.</strong>
</p>

<p align="center">
  <a href="https://github.com/joeldroid/JNotes/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/joeldroid/JNotes/actions/workflows/ci.yml/badge.svg"></a>
  <a href="https://github.com/joeldroid/JNotes/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/joeldroid/JNotes"></a>
  <img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white">
  <img alt="Blazor WebAssembly" src="https://img.shields.io/badge/Blazor-WebAssembly-512BD4?logo=blazor&logoColor=white">
  <img alt="PostgreSQL" src="https://img.shields.io/badge/PostgreSQL-index%20%26%20accounts-4169E1?logo=postgresql&logoColor=white">
  <img alt="Docker" src="https://img.shields.io/badge/Docker-ready-2496ED?logo=docker&logoColor=white">
</p>

<p align="center">
  <a href="#features">Features</a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="docs/README.md">Documentation</a>
</p>

---

JNotes is built with Blazor (.NET 11): the notes UI runs in the browser (WebAssembly) over a private same-origin API, and Administration runs on Blazor Server. Notes are stored
as portable markdown files on disk — copy the folder and every note is a readable `.md` file in
any editor. A single PostgreSQL database holds user accounts and settings, and the note index that
makes notes fast to search/list; the index tables are a derived cache, never the source of truth —
the markdown files always are.

The very first time you run JNotes, you'll land on a setup screen to create the admin account —
see [Authentication](docs/authentication.md) for that flow, adding more users, and OIDC.

## How this project is built

JNotes is developed with the assistance of AI tools. It is **AI-assisted software engineering, not
"vibe coding"**: AI is used as a productivity aid for drafting code, tests and documentation, while
design decisions, architecture and scope remain with the maintainer. Every contribution that lands
in this repository, whether AI-generated or hand-written, is reviewed, tested and approved by a
human before it is merged.

## Screenshots

<p align="center">
  <img src="docs/images/note-list.jpg" alt="The notes list grouped by date, with open note tabs and a tag tree in the sidebar" width="800">
  <br>
  <em>Your notes, grouped by when they were last updated, with the tag tree and open note tabs.</em>
</p>

<p align="center">
  <img src="docs/images/note-view.jpg" alt="A note in Reading, with headings, a task list and a mermaid flowchart, and its outline and details on the right" width="800">
  <br>
  <em>Reading a note: markdown, task lists and mermaid diagrams, with an outline and the note's details alongside.</em>
</p>

<p align="center">
  <img src="docs/images/note-editor.jpg" alt="The note editor in Source, with a markdown toolbar over the note's text" width="800">
  <br>
  <em>Editing the markdown source with a toolbar; switch back to Reading with Ctrl/Cmd+E. Changes are saved automatically.</em>
</p>

## Features

- **Notes** — free-form markdown, with `mermaid` code blocks rendered as diagrams (toolbar buttons insert a starter flow chart), and images inserted with the **Image** button or by pasting one (PNG, JPEG, GIF or WebP, up to 10 MB). Changes are saved automatically.
- **Source and Reading** — each note opens for reading; switch to the markdown source and back with the button above it or **Ctrl/Cmd+E**. An outline of the headings, the note's details and who it's shared with sit beside it.
- **Tag tree** — the sidebar shows your notes as folders by tag, and a `/` in a tag (`home/renovation`) nests one folder inside another; a tag page lists every note under a folder.
- **Tabs and a remembered workspace** — Ctrl/Cmd+click or middle-click a note to open it in a new tab, plus one tab for the other pages; the tabs, sidebars and open folders come back after a reload (kept in the browser, per user, until you sign out).
- **Task lists** — markdown task lists (`- [ ] item` / `- [x] item`) render as read-only checkboxes in previews and in the PDF export; edit the markdown to change them.
- **PDF export (optional)** — an **Export PDF** item in a note's **More actions** menu opens it as a light-themed A4 PDF (images and diagrams included), rendered by a [Gotenberg](https://gotenberg.dev) container. Off unless `GOTENBERG_URL` is set.
- **Agent access (optional)** — under **My account → Connected agents** you can create personal access tokens (read-only or read/write, with an expiry) and connect your own AI agent (Claude Code, Cursor, a script) to an MCP endpoint at `/mcp` that can search and read your notes with four read tools and, with a read/write token, tag, rename, append to and create notes with six write tools (your own notes only, never delete). Off unless `MCP_ENABLED=true`. See [Agent access (MCP)](docs/mcp.md).
- **Note sharing (Read/Edit)** — share a single note with any other user, as view-only or editable (body only); shared notes appear in **All notes**, in search and on a **Shared with me** page. See [Sharing notes](docs/sharing.md).
- **Multi-user with real accounts** — admin-created users, each with their own notes and settings;
  sign in with a password, OIDC, or both.
- **Portable storage** — every note is `notes/<user-id>/<id>.md` with a small YAML front matter
  header (title, tags, timestamps) followed by the markdown body.
- **Recent notes and Trash** — a **Recent** folder in the sidebar lists your ten most recently updated notes; deleting a note moves it to **Trash** until you delete it permanently.
- **Responsive UI** — a hand-built Obsidian-style interface (no UI framework) with dark and light themes (or follow your system's setting), usable on both desktop and mobile.
- **Self-healing index** — the note index is reconciled against the notes folder at startup and
  on demand (Administration → Rescan now), so edits made directly to the files (outside the app, or
  while the container was stopped) are picked up automatically.

## Quick start

With Docker, using the prebuilt image and the minimal [`setup/docker-compose.example.yml`](setup/docker-compose.example.yml) (starts JNotes and PostgreSQL):

```bash
curl -fsSLO https://raw.githubusercontent.com/joeldroid/JNotes/main/setup/docker-compose.example.yml
curl -fsSLO https://raw.githubusercontent.com/joeldroid/JNotes/main/setup/.env.example
mv docker-compose.example.yml docker-compose.yml
cp .env.example .env
```

Edit `.env` and set `POSTGRES_PASSWORD` (compose refuses to start while it is empty; `openssl rand -hex 16` makes a good one). Set `TZ` if you want timestamps in your own time zone, and uncomment the PDF export lines if you want that optional feature (see [PDF export](docs/pdf-export.md)). Then start it:

```bash
mkdir -p ./data && sudo chown -R 1654:1654 ./data   # Linux hosts: the container runs as UID 1654
docker compose up -d
```

JNotes is then at `http://localhost:8080`, and the first visit asks you to create the admin account.

> The `chown` step is needed on Linux, where Docker otherwise creates `./data` owned by root and the app fails with `Access to the path '/data/keys' is denied`. Docker Desktop on macOS/Windows doesn't need it. See [Running with Docker](docs/docker.md) for details.

The image is published to both registries (`linux/amd64`, tagged `latest`, a build version, or a release version):

| Registry | Image |
| --- | --- |
| [Docker Hub](https://hub.docker.com/r/joeldroid/jnotes) | `joeldroid/jnotes` |
| [GitHub Container Registry](https://github.com/joeldroid/JNotes/pkgs/container/jnotes) | `ghcr.io/joeldroid/jnotes` |

The example file uses Docker Hub; to use the GitHub Container Registry instead, change `image:` to `ghcr.io/joeldroid/jnotes:1`. Before putting JNotes on the internet, read [Behind a reverse proxy](docs/docker.md#behind-a-reverse-proxy-https).

To build the image from source instead, use the project's own [`docker-compose.yml`](docker-compose.yml), which also has the optional OIDC settings:

```bash
docker compose up --build
```

Without Docker you need the [.NET 11 SDK](https://dotnet.microsoft.com/download) and a PostgreSQL database:

```bash
dotnet run --project src/JNotes.Web
```

See [Running with Docker](docs/docker.md) and [Running locally](docs/running-locally.md) for details.

## Documentation

Full documentation lives in [`docs/`](docs/README.md):

| Page | What's in it |
| --- | --- |
| [Running locally](docs/running-locally.md) | .NET SDK setup, PostgreSQL, first run |
| [Running with Docker](docs/docker.md) | Compose setup, volumes, file permissions |
| [Configuration](docs/configuration.md) | Every environment variable, Data Protection keys, backups |
| [Authentication](docs/authentication.md) | First-run setup, users, OIDC |
| [Sharing notes](docs/sharing.md) | Read/Edit sharing and what each permission allows |
| [PDF export](docs/pdf-export.md) | Optional Gotenberg setup |
| [Agent access (MCP)](docs/mcp.md) | Optional: access tokens and connecting your own AI agent |
| [Note file format](docs/file-format.md) | The on-disk markdown and front matter |
| [Development](docs/development.md) | Project layout, styling, tests, CI |
