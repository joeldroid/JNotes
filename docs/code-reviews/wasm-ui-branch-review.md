# Code review: `feature/wasm-ui` vs `main`

Reviewed by the `reviewer` agent (read-only, static reading only; nothing was built or run).
Scope: Blazor Server to Blazor WebAssembly over a cookie-authenticated `/api`, package upgrades, .NET 11 (3 commits, 185 files).
Date: 2026-11-29. Database is PostgreSQL (Npgsql/EF Core), so the SQL checks were applied to PostgreSQL.

## Verdict

**Approve with comments.** No blockers. Every `/api` endpoint that was read requires auth (except `/api/session`) and gets the group antiforgery filter on non-GETs. Every note, share and image call goes back through Core's per-call access check, there is no admin surface in `/api`, and `returnUrl` and `/logout` are guarded. What is left is input-hardening on the autosave DTO, a silent identity switch in the client's antiforgery retry, and some test gaps.

## Findings

### F1 [Minor] `PUT /api/notes/{id}` trusts the whole client-sent `Note` (nulls, `CreatedAt`)
- **Where:** `src/JNotes.Web/Api/NoteEndpoints.cs:42-51`, `src/JNotes.Core/Notes/NoteService.cs:101-116`, `src/JNotes.Core/Serialization/NoteMarkdownSerializer.cs:56`, `src/JNotes.Contracts/Notes/Note.cs:12-21`
- **Problem:**
  - The endpoint only checks `request.Note.Id == id`. `required` makes System.Text.Json demand that the properties exist, but it still accepts an explicit `null`. If `"tags": null` arrives, `note.Tags.ToList()` in `Serialize` throws an NRE, which becomes a logged Error and a generic 500. A `null` title or body reaches the file and/or index (a NOT NULL index column would fail after the file write, leaving drift for the reconciler to heal).
  - The owner can also set `CreatedAt` to any value, which used to be server-held in the circuit days.
  - An undefined `Scope` integer (enums accept numbers by default) silently takes the `ContentOnly` path.
  - The damage stays within the caller's own note: an Edit recipient only reaches `current.Body = note.Body`, and could empty the body anyway. So this is about robustness and data hygiene, not authz.
- **Fix:** Validate at the endpoint: return 400 `validation` for a null Title/Body/Tags or a null tag element, and reject undefined `Scope`. On the owner path, keep the stored `CreatedAt` instead of the client's.
- **Confidence:** High for the null-tags NRE. Medium that STJ does not enforce nullable annotations by default in net11 `JsonSerializerDefaults.Web` (`RespectNullableAnnotations` is opt-in as far as the reviewer knows; a test PUT with `"tags":null` settles it).

### F2 [Minor] Antiforgery retry can silently switch to a different user
- **Where:** `src/JNotes.Client/Api/JNotesApiClient.cs:124-129`, `src/JNotes.Client/Auth/ClientSession.cs:19`, `src/JNotes.Client/Auth/SessionAuthenticationStateProvider.cs:13`
- **Problem:** Tab A is signed in as alice. Another tab in the same browser signs out and signs in as bob. Tab A's next write gets 400 `antiforgery`, because the token is bound to alice's identity and the cookie is now bob's. The client then refreshes `/api/session` (now bob's token) and retries, which succeeds as bob. For example, alice's unsaved `/notes/new` draft gets created in bob's account, or her pasted image lands in bob's folder. `SessionAuthenticationStateProvider` never raises `NotifyAuthenticationStateChanged`, so the UI keeps showing alice. This matters on a shared computer.
- **Fix:** Before retrying, compare `session.Current.UserId` before and after the refresh. If it changed (or the session is now anonymous), call `IUnauthorizedHandler` / force a reload instead of retrying.
- **Confidence:** High (follows from the code; antiforgery tokens are bound to the claim uid, and `Post_with_another_users_token_is_400` confirms the 400).

### F3 [Minor] Stolen-session persistence via `POST /api/account/password` for OIDC-only accounts; sessions survive a password change
- **Where:** `src/JNotes.Core/Users/AccountService.cs:48-54`, `src/JNotes.Web/Auth/CookiePrincipalValidator.cs:27-34`
- **Problem:** An OIDC-only account (no `PasswordHash`) can set a password without any re-authentication. A leaked 14-day cookie can therefore be turned into a permanent password credential whenever password login is enabled. Also, the validator checks only existence and role, so changing your password does not sign out other sessions.
- **Context:** This behaved the same in the circuit and `CLAUDE.md` documents it as accepted, but it is now a plain HTTP call.
- **Fix (follow-up):** Add a security stamp (or a password-hash version) to the cookie claims, compare it in `CookiePrincipalValidator`, and consider requiring a fresh OIDC sign-in before "set password".
- **Confidence:** High.

### F4 [Minor] Domain exception messages are echoed verbatim into `detail`
- **Where:** `src/JNotes.Web/Api/ApiExceptionFilter.cs:28-31`
- **Problem:** For mapped exceptions the filter returns `ex.Message` as the problem `detail`. The ones the reviewer read (note not found, read-only, password policy) are safe, but any future mapped exception whose message includes a path or host would leak it. Unmapped exceptions correctly get a generic message.
- **Fix:** Either add a comment on `ApiErrorMapper` that mapped exceptions' messages are user-facing, or give each code a fixed client message.
- **Confidence:** Medium (not every exception class's message was read).

### F5 [Suggestion] Small robustness gaps in the WASM boot and editor
- **Where:** `src/JNotes.Client/Program.cs:18`; `src/JNotes.Client/Pages/NoteEditor.razor:162-172, 560-567`
- **Problem:**
  - `ClientSession.LoadAsync()` throws on any non-2xx or network error, so a transient 5xx on `/api/session` leaves the tab stuck on "Loading JNotes…" with only a console error.
  - In `NoteEditor`, if the component is disposed while the `import` in `OnAfterRenderAsync(firstRender)` is still pending, `attach` runs afterwards and the listener plus the `DotNetObjectReference` leak.
- **Fix:** Catch the session load failure and show a retry message. In the editor, check a `_disposed` flag after the import before calling `attach`.
- **Confidence:** Medium.

## Test gaps
- **`JNotes.ApiTests/ApiAuthTests`:** an enumeration test over `EndpointDataSource` that asserts every `/api` endpoint except `GET /api/session` has authorization metadata; every non-GET `/api` endpoint goes through `ApiAntiforgeryFilter`; no route exists under `/api` for admin, users, settings, reconcile or cleanup. Today only POST (notes) and an upload are tested without the header; PUT and DELETE rely on the group filter with no test.
- **`NotesApiTests`:** PUT with `null` tags/title/body and with an undefined `scope` should give 400, not 500. Also assert an owner can't overwrite `CreatedAt`, if F1's fix is adopted.
- **`ClientContractTests`:** the antiforgery retry after the session identity changed should not be resent as the new user.
- **`ImageApiTests`:** a chunked upload with no `Content-Length` over the cap gives 413 and leaves no partial file (the `Content-Length` early refusal is tested; the streaming cut-off is covered only by Core).

## Needs a manual or runtime check
- **Docker:** `docker compose up --build`, then check `_framework/dotnet.js`, one `*.wasm` and `blazor.web.js` with `Accept-Encoding: br`, per `CLAUDE.md`. The Dockerfile change (adds the Contracts/Markdown/Client csproj files before restore, no `--no-restore`) looks right, but it was not built.
- **11.0.0 packages:** that every `11.0.0` package (including `Npgsql.EntityFrameworkCore.PostgreSQL` 11.0.0 and `dotnet-ef` 11.0.0) and the `sdk:11.0`/`aspnet:11.0` images actually resolve. The versions are consistent across all csproj files, but nothing was restored.
- **Shared-browser user switch:** sign in as user A in one tab and as user B in another, then edit in the first tab, to confirm F2.
- **Large notes:** first-load size and per-keystroke preview latency on a large note in WASM (`CLAUDE.md` lists both as manual checks).

## What looks good
- The authz model holds over HTTP. `NoteService.ResolveAccessAsync` and `NoteSharingService.RequireOwnerAsync` are re-run on every call; the Edit-recipient write goes through the body-only CAS merge; and uploads use `RequireBodyEdit` and the owner's folder. Trash, restore and purge stay own-folder only.
- Redirect and CSRF handling is solid: `LocalUrl.IsLocal` rejects `//`, `/\`, backslashes and control characters and is applied to both `Login.razor` and `/login/oidc`; `SameOriginRequest` rejects `same-site` as well as `cross-site` on `/logout`; `/api` answers 401/403 with no redirect, sends `no-store`, and returns JSON errors with status pages disabled; the antiforgery token is only issued to authenticated sessions.
- The architecture rules are respected: Client references only Contracts and Markdown; dual-mode layout components inject only services registered on both sides; `BannedSymbols` is unchanged in Web; every DTO type traced has a `[JsonSerializable]` entry.

## Not reviewed (or only skimmed)
- **Not opened:** `tests/JNotes.UiTests/**`; the `tests/JNotes.Tests` changes; the docs (`docs/**`, README, the `CLAUDE.md` diff, `docs/plans/wasm-ui.md`); `NavMenu`/`AccountMenu`/`RecentNotes`/`RedirectToLogin`; the Markdown project internals; `SessionTimeZoneProvider`; `HttpImageUploadService`/`HttpNoteSharingService`; `Settings.razor` beyond the diff hunk; EF migrations (none in the diff).
- **Only spot-checked:** the ApiTests (test names, not bodies); the Client pages (`NoteEditor` and `MarkdownPreview` read, the rest grepped for injections only: `NoteView`, `NoteList`, `Trash`, `SharedWithMe`, `Account`, `ChangePassword`, `TagInput`, `TextNoteEditor`, `NoteSharePanel`).
