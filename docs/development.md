# Development

## Project layout

```
JNotes.slnx
src/
  JNotes.Contracts/  DTOs, the page-facing service interfaces and the JSON source-generation context shared by browser and server (no runtime packages)
  JNotes.Markdown/   Markdown rendering (Markdig): runs in the browser for the preview and on the server for PDF export
  JNotes.Client/     Blazor WebAssembly UI: pages, layout, components, and the HttpClient-based services that call /api
  JNotes.Core/       Domain models, front-matter serialization, file storage, note indexing, EF Core/PostgreSQL
  JNotes.Web/        Composition root (Program.cs): the /api endpoints, login/setup and the host of the WebAssembly app
tests/
  JNotes.Tests/      xUnit tests for JNotes.Core
  JNotes.ApiTests/   xUnit tests of the /api endpoints and the client services (run by default; need PostgreSQL)
  JNotes.UiTests/    Opt-in Playwright browser tests (drive the real app in-process)
```

The UI runs **in the browser**, so `JNotes.Client` can't reach PostgreSQL or the notes folder: it talks to a private
same-origin REST API under `/api` (in `JNotes.Web/Api/`) through `Http*` implementations of the interfaces declared in
`JNotes.Contracts`, and Core implements those same interfaces on the server. Core still makes every access check; the client is
untrusted. `JNotes.Client` never references `JNotes.Core` (a test pins this). Administration (`/settings`) is a WebAssembly page
like the others, over `/api/admin`: those endpoints require the Admin role, and Core checks the caller's live account again.

`JNotes.Web` never touches the filesystem or EF Core/PostgreSQL directly — it only consumes
`INoteService`, `ISettingsService`, `INoteIndexReconciler`, `IUserRepository`,
`IUserManagementService`, `IAccountService`, `IAdministrationService`, `IImageService`, `IImageCleanupService`, `INoteExportService`,
`INoteSharingService`, `IApiTokenService`, `IApiTokenAuthenticator`, `IAgentNoteService`, and `IPasswordVerifier` (declared in
`JNotes.Contracts` or `JNotes.Core`). This is enforced at build time via
`Microsoft.CodeAnalysis.BannedApiAnalyzers` (`src/JNotes.Web/BannedSymbols.txt`; the Client, Contracts and Markdown projects have their own).

### Styling

The UI is JNotes's own: no UI framework or component library. The shared components (icons, dialogs, menus, combobox,
alerts) are in `src/JNotes.Client/Components/`, with their small DOM behaviour in `src/JNotes.Web/wwwroot/js/ui.js`; the
icons are shapes from [Lucide](https://lucide.dev) (ISC, see `LUCIDE-LICENSE.txt` beside them). The CSS is plain, modern
CSS — hand-authored files served directly from `src/JNotes.Web/wwwroot/css/`, no build step, no Node.js, no CSS
preprocessor. `tokens.css` holds the design tokens (fonts, sizes, dark and light colours, and the accent), `base.css` the
element defaults and `controls.css` the shared controls; `variables.css` defines app-specific custom properties
(`:root { --note-editor-height: 60vh; ... }`); `shell.css`, `note-editor.css`, `note-list.css` and the rest are one file per
concern, using native CSS nesting (`&`) instead of a Sass equivalent; `app.css` pulls them all together with native
`@import`. Add a new concern as its own `.css` file and `@import` it from `app.css`.

Menus and dialogs use the browser's `popover` attribute and `<dialog>` element, which need Chromium 114+, Safari 17+ or
Firefox 125+.

The UI uses the system font stack and makes no external font requests. The Roboto font vendored under `wwwroot/lib/roboto`
(latin subset, SIL OFL 1.1) is used only by the PDF export.

[mermaid](https://mermaid.js.org) (diagram rendering) is vendored the same way under
`wwwroot/lib/mermaid` (pinned to 11.17.2, MIT). The browser only loads it when a note actually
contains a diagram, so JNotes still works with no internet access.

## Tests

```bash
dotnet test JNotes.slnx
# a single test:
dotnet test tests/JNotes.Tests --filter "FullyQualifiedName~NoteGroupingTests"
# the /api endpoints and the browser-side services:
dotnet test tests/JNotes.ApiTests
```

The integration and `Users` suites, and `JNotes.ApiTests`, need a **real PostgreSQL** (same `docker run` line as above;
override with `JNOTES_TEST_POSTGRES_CONNECTION_STRING`). Each test class creates and drops its own
`jnotes_test_<guid>` (or `jnotes_api_<guid>`) database, so the configured user needs `CREATEDB` (the official image's
`POSTGRES_USER` is a superuser, so the documented `docker run` just works).

### Browser tests (opt-in)

`tests/JNotes.UiTests` is a Playwright (Chromium) suite that starts the real app in the test process, on a free
local port with its own throwaway `jnotes_ui_<guid>` database and temp folders, signs in through the real login
form, and clicks through the UI. It needs the same PostgreSQL as the other tests; one test also needs
[Gotenberg](pdf-export.md) on `http://localhost:3000` and is skipped when it is not there. Plain
`dotnet test JNotes.slnx` builds the project but reports all of its tests as **Skipped**; to run them:

```bash
JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests
JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests --filter "FullyQualifiedName~SharingTests"   # one class
JNOTES_UI_TESTS=1 JNOTES_UI_HEADED=1 JNOTES_UI_SLOWMO=250 dotnet test tests/JNotes.UiTests      # watch it
```

The first run downloads Chromium (about 150 MB, into the Playwright cache, e.g. `~/Library/Caches/ms-playwright`
on macOS); later runs reuse it. Test-only variables:

| Variable | Default | Purpose |
|---|---|---|
| `JNOTES_UI_TESTS` | unset | `1` turns the suite on; otherwise every UI test is Skipped. |
| `JNOTES_UI_HEADED` / `JNOTES_UI_SLOWMO` | off / `0` | Show the browser window / pause this many ms between actions. |
| `JNOTES_UI_GOTENBERG_URL` | `http://localhost:3000` | Gotenberg for the PDF test (Skipped if `/health` doesn't answer). |
| `JNOTES_UI_ARTIFACTS` | `<test output>/ui-artifacts` | Where a failing test writes its screenshot, Playwright trace and problem list. |
| `JNOTES_UI_SKIP_BROWSER_INSTALL` | unset | `1` skips the automatic Chromium install (e.g. you installed it yourself). |

The notes UI is WebAssembly, so the first page load in a run downloads and starts the .NET runtime (a few seconds in a Debug
build); the tests wait for the app layout rather than for a network event. The suite deliberately leaves out what a browser
script can't judge: clipboard image paste, how the exported PDF looks, legibility in either theme, the "Leave site?" prompt on closing
a tab with unsaved edits, and the first-load size are still checked by hand.

## Other commands

```bash
dotnet build JNotes.slnx
dotnet format JNotes.slnx
dotnet ef migrations add <Name> --project src/JNotes.Core --startup-project src/JNotes.Core -o Data/Migrations
dotnet ef database update --project src/JNotes.Core --startup-project src/JNotes.Core
```

`dotnet ef` is installed as a local tool (`.config/dotnet-tools.json`) — run `dotnet tool restore`
once after cloning if `dotnet ef` isn't found.

## Continuous integration

GitHub Actions (`.github/workflows/`) runs on pull requests to `main`, and pushes to `main`, that change
anything under `src/`: it builds the solution and runs the full test suite against a `postgres:18-alpine`
service container. No secrets are needed and nothing is pushed. A change that only touches docs, tests or other
files outside `src/` doesn't start the workflow; it can also be run by hand (`gh workflow run ci.yml`).

Publishing is manual and driven by GitHub Releases. Publishing a release (not a draft, and not marked
*pre-release*) whose tag contains a version `X.Y.Z` (for example `1.0.1` or `v1.0.1`; the release UI can create the tag)
repeats the build and tests and, only if they pass, publishes
`joeldroid/jnotes` to Docker Hub and `ghcr.io/joeldroid/jnotes` to the GitHub Container Registry
(`linux/amd64` only, the same tags on both) with the Docker tags `X.Y.Z`, `X` and `latest`: a `1.0.1` or `v1.0.1` tag becomes
`1.0.1`, `1` and `latest` (a `0.x.y` tag gets no bare `0` tag). Pre-releases publish nothing. A tag with no `<n>.<n>.<n>` version
fails the run before anything is pushed. The image's app version (shown at the bottom of the sidebar) is that same `X.Y.Z` (the workflow passes it as the
Docker build argument `JNOTES_VERSION`); any other build, including a plain `docker build`, reports `0.0.0-dev`.
Pushes to `main` and bare tag pushes publish nothing. Publishing needs the repository variable
`DOCKERHUB_USERNAME` and the secret `DOCKERHUB_TOKEN` (a Docker Hub access token with Read & Write).
The GitHub Container Registry push needs no extra
secret (it uses the built-in `GITHUB_TOKEN`); a new package starts out private, so make it public once under the
repository's *Packages* → *Package settings* if anyone else should be able to pull it.
