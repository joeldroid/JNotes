# Plan: Fix the WASM UI review findings (F1, F2, F4, F5 and the test gaps)

Source: `docs/code-reviews/wasm-ui-branch-review.md`. Branch: `fix/wasm-ui-review-findings` (from `feature/wasm-ui`).

## Goal
Harden the `/api` seam and the WASM client against the issues in the review:
- `PUT /api/notes/{id}` rejects malformed notes with 400 `validation` instead of a 500, and an owner can no longer rewrite `CreatedAt`.
- The client's antiforgery retry never resends a write as a different user.
- The `detail` contract is documented.
- A failed session load on boot shows a Retry message instead of hanging on "Loading JNotes…".
- The editor no longer leaks its JS listener when it is disposed early.
- The missing tests are added.

## Context found
**What each finding looks like in the code**
- **F1, confirmed, with one correction.**
  - `Note.Tags` (`src/JNotes.Contracts/Notes/Note.cs:14`) is not `required` and defaults to empty. `Title`, `Body`, `Id`, `CreatedAt` and `UpdatedAt` are `required`.
  - So a missing `title`/`body` fails JSON binding (a framework 400, not ours). An explicit `null` is expected to be accepted, because `RespectNullableAnnotations` is opt-in. **UNVERIFIED for net11:** the new `JsonContractTests` cases below settle it.
  - `NoteMarkdownSerializer.Serialize` (`src/JNotes.Core/Serialization/NoteMarkdownSerializer.cs:56`) calls `note.Tags.ToList()`, so null tags cause a NullReferenceException and then a generic 500.
  - Owner path `NoteService.AutosaveAsync` (`src/JNotes.Core/Notes/NoteService.cs:101-116`) writes the client's `CreatedAt`.
  - **Correction to the review:** an undefined `Scope` takes the *full Metadata* path for an owner (`scope == ContentOnly` is false, so `WriteAndIndexAsync` runs), and the narrow ContentOnly index update for a recipient (`IndexSavedAsync` checks `== Metadata`). It is accepted either way, because `JNotesJsonContext` is `[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]` and the string-enum converter allows integers by default.
  - The current endpoint (`src/JNotes.Web/Api/NoteEndpoints.cs:42-61`) checks only `Note is null || Note.Id != id`.
  - `POST /api/notes` has the same null-tag-element hole (`request.Tags ?? []`, then `CreateAsync`, then `Serialize`).
- **F2, confirmed.** `JNotesApiClient.SendAsync` (`src/JNotes.Client/Api/JNotesApiClient.cs:124-129`) calls `session.RefreshAsync` and then `continue`. `ClientSession.RefreshAsync` (`src/JNotes.Client/Auth/ClientSession.cs:19`) overwrites `Current` unconditionally, so the browser adopts the other user's token. Even after a redirect the user can cancel, later writes would go out as that user.
  - `ApiAuthTests.Post_with_another_users_token_is_400` already proves that the server returns 400 `antiforgery` for a mismatched token.
  - `RefreshAsync` is used only at `JNotesApiClient.cs:127`.
- **F4, confirmed, plus a second echo path the review missed.** `ApiExceptionFilter.cs:28-31` echoes `ex.Message`.
  - Every mapped type is a JNotes Contracts exception with a fixed or user-input message: `NoteNotFoundException` "Note '{id}' was not found.", `ImageTooLargeException`, `UnsupportedImageException`, `IncorrectPasswordException`, `DuplicateEmailException`/`InvalidEmailException` (echo the caller's own input), `NoteAccessDeniedException`/`PasswordPolicyException` (Core passes fixed strings: `NoteService.cs:252`, `NoteSharingService.cs:78`, `AccountService.cs:39`).
  - Second path: `ApiResults.InvalidOperation` (`src/JNotes.Web/Api/ApiResults.cs:17-18`), used by the `PUT /api/account/profile` and `PUT …/shares/{userId}` endpoints, echoes *any* `InvalidOperationException` thrown inside those calls, including one from the framework or EF.
- **F5, confirmed.** `src/JNotes.Client/Program.cs:18` awaits `LoadAsync()` with no catch. `NoteEditor.razor:162-172` creates `_selfReference`, awaits the import, then calls `attach`. `DisposeAsync` (`:531-568`) skips the detach while `_lifecycleModule` is still null and disposes `_selfReference`. After that the late `attach` gets a disposed reference, or the module leaks. There is no `_disposed` field today.
- **Test gaps, confirmed.**
  - `ApiAuthTests` has antiforgery tests only for `POST /api/notes`; `ImageApiTests` has one only for the upload.
  - No endpoint enumeration exists.
  - The over-cap upload test (`An_image_over_the_cap_is_413_image_too_large`) sends a `Content-Length`, so the endpoint's early `TooLarge` refusal answers. The streaming cut-off in `FileSystemImageStore.SaveAsync` (`src/JNotes.Core/Storage/FileSystemImageStore.cs:16-57`, which deletes the partial file in `catch`) is never reached over HTTP.

**Where things live**
- `ApiEndpoints.MapJNotesApi` (`src/JNotes.Web/Api/ApiEndpoints.cs`): the group runs `RequireAuthorization()`, then `ApiExceptionFilter`, then `ApiAntiforgeryFilter`; `/api/session` is `.AllowAnonymous()` (`SessionEndpoints.cs:35`).
- Endpoint filters are not visible in endpoint metadata, so antiforgery coverage has to be tested by behaviour. Body binding runs before filters, so the test must send a body that binds (`{}` works for every JSON DTO here).
- `.jn-boot` placeholder: `src/JNotes.Web/Components/App.razor:22-26`, styled in `src/JNotes.Web/wwwroot/css/boot.css`. `PageRenderModes.WebAssembly` exists (`src/JNotes.Web/Components/PageRenderModes.cs:15`).
- Existing JS lives in `src/JNotes.Web/wwwroot/js/`. Modules are imported as `"./js/…"`.

**Test conventions**
- `ApiTestClient` (`SignInAsync`, static `LoginAsync(HttpClient, user, pw)`, `SendAsync(method, url, content, csrf, token)`, `AssertProblemAsync`); `ApiAppFixture` (`NotesPath`, `Alice`/`Bob`/`Admin`, `Services`, `CreateClient`).
- `ClientContractTests.ClientForAsync` builds `ClientSession` and `JNotesApiClient` over the signed-in `HttpClient`, plus `RecordingUnauthorizedHandler`.
- `UiSession.StartAsync`/`RunAsync`/`Allow(regex)`/`GotoInteractiveAsync`; `Ui.NewNoteButton(page)`; `app.Admin` has a stored cookie.
- Core: `tests/JNotes.Tests/Integration/NoteServiceTests.cs` (`_fixture.NoteService`, `PathForUserA`); `tests/JNotes.Tests/Contracts/JsonContractTests.cs`.

**Rules that apply**
- Client never references Core.
- Every new DTO needs `[JsonSerializable]`. None are planned.
- Web may not touch `File`/`Directory`/`DbContext`, so the stored-`CreatedAt` read must live in Core.
- ApiTests need the standing `jnotes-debug-db` on localhost:5432. Never stop, remove or recreate the debug containers.
- Dual-mode layout components may not inject WASM-only services. This is why the boot failure UI is plain JS on the host page, not a component.
- Update CLAUDE.md and docs where documented behaviour changes.
- `scripts/scratch-app.sh` does **not** exist on this branch. Manual runs use explicit environment variables (below).

## Steps

### Phase 1: F1, validation of the autosave DTO and a server-held `CreatedAt`
1. **`src/JNotes.Web/Api/NoteEndpoints.cs`, `MapPut("/{id:guid}")`.** After the existing id check and before the `try`, add the following in this order:
   - `request.Note.Title is null` gives `ApiResults.Validation("A note needs a title (it may be empty).")`.
   - `request.Note.Body is null` gives `Validation("A note needs a body (it may be empty).")`.
   - `request.Note.Tags is null || request.Note.Tags.Any(t => t is null)` gives `Validation("Tags must be a list of strings.")`.
   - `!Enum.IsDefined(request.Scope)` gives `Validation("Unknown save scope.")`.

   Do **not** reject empty or whitespace titles: existing notes may legitimately have an empty title ("Untitled"). Add a short comment that a JSON `null` passes System.Text.Json because nullable annotations aren't enforced, and that `Serialize` would otherwise throw a NullReferenceException after the access check.
2. **Same file, `MapPost("")`.** After the title check, add `request.Tags?.Any(t => t is null) == true` giving `Validation("Tags must be a list of strings.")`. Same class of bug, one line.
3. **`src/JNotes.Core/Notes/NoteService.cs`, `AutosaveAsync`, owner branch (line 101 onwards).** Before stamping `UpdatedAt`:
   - Read the stored creation time: `var stored = await _fileStore.ReadAsync(ownerId, note.Id, cancellationToken);`.
   - Wrap that in `try/catch (NoteParseException)`. On a parse failure keep the caller's `CreatedAt`, with the comment "corrupted front matter: this save rewrites the file, as it always did".
   - If `stored.CreatedAt != note.CreatedAt`, replace the local `note` with a copy: `new Note { Id = note.Id, Title = note.Title, Tags = note.Tags, CreatedAt = stored.CreatedAt, UpdatedAt = note.UpdatedAt, Body = note.Body }`. `CreatedAt` is `init`-only, so a copy is the only way.
   - Then continue exactly as today (`note.UpdatedAt = DateTimeOffset.UtcNow; …`) and return that instance.
   - Add a comment: "CreatedAt is server-held: over HTTP the client is untrusted".
   - A `NoteNotFoundException` from `ReadAsync` (trashed between the access check and the read) propagates as a 404. This is better than today, where `WriteAsync` would recreate the file.
4. Build: `dotnet build JNotes.slnx`.

### Phase 2: F2, no identity switch on the antiforgery retry
5. **`src/JNotes.Client/Auth/ClientSession.cs`.**
   - Keep `LoadAsync`.
   - Replace `RefreshAsync` with `public async Task<bool> RefreshIfSameUserAsync(CancellationToken cancellationToken = default)`. It fetches `/api/session` into a local (the same `GetFromJsonAsync` call). It adopts the result (`Current = fresh`) and returns `true` only if `fresh.IsAuthenticated && fresh.UserId is { } id && id == Current.UserId`. Otherwise it leaves `Current` **unchanged** and returns `false`.
   - Update the class doc comment to match.
   - Not adopting is deliberate: if the user cancels the redirect's "Leave site?" prompt, later writes still carry the old token and keep failing, instead of succeeding as the new user.
6. **`src/JNotes.Client/Api/JNotesApiClient.cs`, `SendAsync`, lines 124-129.** Replace the retry branch with:
   ```csharp
   if (problem?.Code == ApiErrorCodes.Antiforgery && attempt == 0)
   {
       if (await session.RefreshIfSameUserAsync(cancellationToken)) { continue; }
       // Another tab signed out or signed in as someone else: never resend this write under the new identity.
       unauthorized.OnUnauthorized();
       throw new ApiException(401, ApiErrorCodes.Antiforgery, "You were signed in as someone else in another tab. Sign in again.");
   }
   ```
   The synthetic 401 is intentional: every page already swallows `ApiException.IsUnauthorized` quietly. Update the comment on the class and the method.
7. Build.

### Phase 3: F4, document the `detail` contract (least invasive option: documentation plus a guard test, no behaviour change)
8. **`src/JNotes.Web/Api/ApiErrorMapper.cs`, class XML doc.** Add: "The mapped exception's `Message` is sent to the browser verbatim as the problem `detail` (see `ApiExceptionFilter`). Only map JNotes-owned exception types whose messages are written for the user and never contain paths, hosts, connection strings or other internals. If such an exception ever needs to carry internals, map it with a fixed detail instead."
9. **`src/JNotes.Web/Api/ApiExceptionFilter.cs`, line 28 block.** Add a one-line comment pointing at that contract.
10. **`src/JNotes.Web/Api/ApiResults.cs`, `InvalidOperation`.** Add an XML doc saying its message is user-facing: Core's own `InvalidOperationException`s on the profile and share endpoints are written for the user. Also note the known residual risk: an `InvalidOperationException` thrown by the framework inside those calls would be echoed too.

### Phase 4: F5, boot failure message and the editor's late attach
11. **New `src/JNotes.Web/wwwroot/js/boot-failure.js`.** A *classic* script, not a module, so it is already loaded if the server later becomes unreachable. It defines `window.jnotesBoot = { showSessionLoadFailure() { … } }`, which:
    - finds `.jn-boot` (returns if it is missing);
    - sets `role="alert"`;
    - sets `textContent` to `JNotes couldn't reach the server. `;
    - appends a `<button type="button" class="jn-boot-retry">Retry</button>` whose click calls `location.reload()`.

    Use DOM APIs only (no `innerHTML`).
12. **`src/JNotes.Web/Components/App.razor`.** Inside `<body>`, before the `blazor.web.js` script, add:
    ```razor
    @if (RenderModeForPage == PageRenderModes.WebAssembly)
    {
        <script src="@Assets["js/boot-failure.js"]"></script>
    }
    ```
13. **`src/JNotes.Web/wwwroot/css/boot.css`.** Add a `.jn-boot-retry` rule: margin-left, padding, `cursor: pointer`, and a border/colour using `var(--mud-palette-primary, #90caf9)` with literal fallbacks, because the palette variables don't exist before `MudThemeProvider` renders.
14. **`src/JNotes.Client/Program.cs`.** Replace line 18 with a bounded load:
    - Up to 3 attempts, `await Task.Delay(1000)` between them, catching `HttpRequestException`, `System.Text.Json.JsonException`, `NotSupportedException` and `TaskCanceledException`.
    - On final failure:
      - Log at **Warning** via `host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("JNotes.Client.Boot")`. Warning maps to `console.warn`, so the UI suite's console.error watch isn't tripped.
      - Call `await host.Services.GetRequiredService<IJSRuntime>().InvokeVoidAsync("jnotesBoot.showSessionLoadFailure")`, guarded by `try/catch (JSException)`.
      - `return;` without `RunAsync()`.
    - Add `using Microsoft.JSInterop; using Microsoft.Extensions.Logging;`.
    - Using `IJSRuntime` before `RunAsync` is the documented WASM pattern (the culture sample).
    - **UNVERIFIED:** whether `blazor.web.js` logs an error when `Main` returns without `RunAsync`. If the UI test in the tests section reports a `pageerror` or `console.error` from that, replace `return;` with `await Task.Delay(Timeout.InfiniteTimeSpan);`.
15. **`src/JNotes.Client/Pages/NoteEditor.razor`.**
    - Add the field `private bool _disposed;`.
    - Make `_disposed = true;` the first statement of `DisposeAsync`.
    - Rewrite `OnAfterRenderAsync(firstRender)` as follows:
      - `var module = await JSRuntime.InvokeAsync<IJSObjectReference>("import", "./js/editor-lifecycle.js");`
      - `if (_disposed) { await module.DisposeAsync(); return; }`
      - Then `_lifecycleModule = module; _selfReference = DotNetObjectReference.Create(this); await module.InvokeVoidAsync("attach", _selfReference);`.

      This means the `DotNetObjectReference` is created *after* the import. WASM is single-threaded, so there is no await between the check and the assignment.
16. Build.

### Phase 5: Docs
17. **`CLAUDE.md`, "HTTP API (`/api`)".**
    - CSRF bullet: replace "refreshes `ClientSession` and **retries once**" with "refreshes `ClientSession` and retries once **only if `/api/session` still reports the same signed-in user** (`ClientSession.RefreshIfSameUserAsync`, which otherwise leaves the old session in place); a different or anonymous user invokes `IUnauthorizedHandler` and throws a 401 `ApiException`, so a write is never resent as someone else".
    - Errors bullet: add that a mapped exception's message is the user-visible `detail`, so only JNotes-owned exceptions with user-facing messages may be mapped (see `ApiErrorMapper`).
    - Add one sentence: "`PUT /api/notes/{id}` rejects a null title, body, tags or tag element and an undefined `scope` with 400 `validation`; an owner's save keeps the file's `CreatedAt` (server-held)."
18. **`CLAUDE.md`, "Render-mode split".** In the prerender paragraph, after the `/api/session` sentence, add: "If that load fails (3 tries, 1 s apart), `Program.cs` doesn't start the app; `wwwroot/js/boot-failure.js` (a classic script App.razor loads for WASM pages) turns `.jn-boot` into 'JNotes couldn't reach the server.' with a Retry (reload) button."
19. **`CLAUDE.md`, "Notes UI" autosave.** In the `TextNoteEditor`/editor-lifecycle sentence, add that the import is checked against `_disposed` before `attach`.
20. **`CLAUDE.md`, "Tests".** Add `BootFailureTests` to the UiTests "Covers" list, and the endpoint enumeration to the ApiTests coverage line.
21. **`docs/running-locally.md` line 11-12.** Append: "If the server can't be reached at that point, the placeholder turns into a message with a Retry button."

## Tests to add or update
All ApiTests and integration tests need PostgreSQL on localhost:5432 (the standing `jnotes-debug-db`).

**`tests/JNotes.Tests/Contracts/JsonContractTests.cs` (unit).** These pin the STJ behaviour behind F1. If either fails because net11 rejects the input, the endpoint checks become defence in depth and the null-input ApiTests must assert only `400` (drop the `validation` code check), with a note.
- `An_explicit_null_for_non_nullable_Note_members_deserializes_as_null`: deserialize `{"note":{"id":"<guid>","title":null,"tags":null,"createdAt":"2020-01-01T00:00:00Z","updatedAt":"2020-01-01T00:00:00Z","body":null},"scope":"ContentOnly"}` with `JNotesJsonContext.Default.AutosaveNoteRequest`. Assert Title, Tags and Body are null.
- `An_undefined_numeric_scope_deserializes_to_an_undefined_enum_value`: `"scope":99`, assert `!Enum.IsDefined(result.Scope)`.

**`tests/JNotes.Tests/Integration/NoteServiceTests.cs` (integration).**
- `[Theory] [InlineData(NoteSaveScope.ContentOnly)] [InlineData(NoteSaveScope.Metadata)] AutosaveAsync_by_the_owner_keeps_the_stored_CreatedAt(NoteSaveScope scope)`:
  1. Create a note and read the stored `CreatedAt` via `GetAsync`.
  2. Build a copy with `CreatedAt = new DateTimeOffset(2001,1,1,0,0,0,TimeSpan.Zero)` and autosave it.
  3. Assert the returned note's and the re-read file's `CreatedAt` equal the stored value. For Metadata, also assert the `ListAsync` summary's `CreatedAt`.
- `AutosaveAsync_by_the_owner_still_rewrites_a_note_with_corrupted_front_matter`:
  1. Create a note, then overwrite its file (`PathForUserA`) with `"---\ntitle: [unclosed\n---\nbody"`.
  2. Autosave (Metadata) with a valid note object.
  3. Assert no exception and that `GetAsync` now parses with the new body.

**`tests/JNotes.ApiTests/NotesApiTests.cs` (integration).** Send raw JSON with `new StringContent(json, Encoding.UTF8, "application/json")` through `alice.SendAsync(HttpMethod.Put, …)`. Each null case also asserts that the note file's bytes (`Path.Combine(app.NotesPath, app.Alice.Id.ToString(), $"{id}.md")`) are unchanged.
- `Put_with_null_tags_is_400_validation`
- `Put_with_a_null_tag_element_is_400_validation`
- `Put_with_a_null_title_is_400_validation`
- `Put_with_a_null_body_is_400_validation`
- `Put_with_an_undefined_numeric_scope_is_400_validation` (`"scope":99`)
- `Put_by_the_owner_cannot_overwrite_CreatedAt`: GET before, then PUT with `createdAt` 2001-01-01 (Metadata), then GET after. Both the response's and the stored `CreatedAt` equal the value from before.
- `Create_with_a_null_tag_element_is_400_validation`: POST with `"tags":["a",null]`.

**`tests/JNotes.ApiTests/ClientContractTests.cs` (integration).**
- Extend the private `Client` record with `HttpClient Http` and `ClientSession Session`, and populate them in `ClientForAsync`.
- `An_antiforgery_retry_is_not_resent_after_another_user_signed_in_in_the_same_browser`:
  1. `var alice = await ClientForAsync(app.Alice);`
  2. `await ApiTestClient.LoginAsync(alice.Http, app.Bob.Username, app.Bob.Password);` (same cookie jar, so the cookie is now Bob's).
  3. `CreateAsync(title, [], "x")` throws an `ApiException` with `IsUnauthorized`, and `alice.Unauthorized.Calls == 1`.
  4. Call `CreateAsync` a second time: again a 401, and `Calls == 2` (this covers "user cancelled the redirect").
  5. `alice.Session.Current.UserId == app.Alice.Id`.
  6. A fresh `ApiTestClient.SignInAsync(app, app.Bob)` listing `/api/notes?q={title}` is empty.

**New `tests/JNotes.ApiTests/ApiClientSessionChangeTests.cs` (unit, no fixture or collection).**
- Use a canned `HttpMessageHandler`:
  - `GET /api/session` returns an authenticated alice `SessionInfo` first, then an anonymous one.
  - `POST /api/notes` returns 400 with `application/json` `{"status":400,"code":"antiforgery"}` and counts the calls.
- Wire it as `HttpClient { BaseAddress = http://localhost/ }`, then `new ClientSession(http)`, `LoadAsync()`, `new JNotesApiClient(...)` and `new HttpNoteService(...)`.
- `An_antiforgery_failure_whose_refreshed_session_is_anonymous_goes_to_login_without_a_retry`: asserts a 401 `ApiException`, POST count 1, handler calls 1.

**`tests/JNotes.ApiTests/ApiAuthTests.cs` (integration).** Add a helper that enumerates `app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()`:
- Build the path from `RoutePattern.PathSegments`: literal parts as text, parameter parts as `Guid.NewGuid()`.
- Keep the paths starting with `/api/`.
- Take the methods from `IHttpMethodMetadata`.

New tests:
- `Api_endpoint_enumeration_finds_the_expected_routes`. A non-vacuous guard: the set contains `PUT /api/notes/{id}`, `DELETE /api/notes/{id}`, `DELETE /api/trash/{id}`, `PUT /api/account/profile`, `PUT /api/notes/{id}/shares/{userId}`, `POST /api/images` and `GET /api/session`.
- `Every_api_endpoint_requires_authorization_except_GET_session`. Each endpoint has `IAuthorizeData` metadata, and the endpoints with `IAllowAnonymous` are exactly `GET /api/session`.
- `Every_api_endpoint_answers_401_to_an_anonymous_caller_except_GET_session`. Use `app.CreateClient()` and send `{}` JSON on non-GETs. Expect 401 with no `Location`.
- `Every_non_GET_api_endpoint_requires_the_antiforgery_header`. As Alice, send `{}` with `application/json` and `csrf: false`. Assert 400 `antiforgery` for each.
- `No_api_route_exposes_admin_users_settings_reconcile_rescan_or_cleanup`. Check literal segments only, case-insensitive (so `{userId}` doesn't trip it).

**`tests/JNotes.ApiTests/ImageApiTests.cs` (integration).**
- Add a private `NonSeekableStream` wrapper over a `MemoryStream` (`CanSeek => false`), so `StreamContent` can't compute a length and the request goes out without `Content-Length`. In each test, assert `content.Headers.ContentLength is null` as a precondition.
- `A_chunked_upload_over_the_cap_is_413_and_leaves_no_partial_file`: PNG header plus `ImageFormat.MaxBytes + 1` bytes to `POST /api/images`. Expect 413 `image_too_large`. The file set in `{NotesPath}/{Alice.Id}/images` (empty if the folder is missing) is the same before and after.
- `A_chunked_note_scoped_upload_over_the_cap_is_413_and_leaves_no_partial_file_in_the_owners_folder`: same, via an Edit recipient (Bob) on Alice's note.

**`tests/JNotes.ApiTests/ApiErrorMapperTests.cs` (unit).**
- `[Theory][MemberData(nameof(Mapped))] Mapped_exceptions_are_JNotes_Contracts_types` asserts `exception.GetType().Assembly == typeof(Note).Assembly` (the guard for F4's contract).

**New `tests/JNotes.UiTests/BootFailureTests.cs` (Playwright, opt-in), `[Collection(UiCollection.Name)]`.**
- `A_failing_session_load_shows_a_retry_message_and_Retry_loads_the_app`, signed in as `app.Admin`:
  1. `s.Allow(@"http 503: GET .*/api/session")` and `s.Allow(@"console\.error: Failed to load resource: the server responded with a status of 503.*")`.
  2. `await s.Page.RouteAsync("**/api/session", r => r.FulfillAsync(new() { Status = 503, ContentType = "text/plain", Body = "unavailable" }))`.
  3. `await s.Page.GotoAsync("/")`.
  4. Expect the text "JNotes couldn't reach the server." to be visible (timeout 30 s), the Retry button to be visible, and `.mud-layout` to have count 0.
  5. `await s.Page.UnrouteAsync("**/api/session")`, then click Retry.
  6. `.mud-layout` `WaitForAsync` (30 s), then expect `Ui.NewNoteButton(s.Page)` to be visible.

  This uses Playwright's network fulfilment to inject a fault. Nothing in the app is mocked.

## Manual verification (for the tester)
Never stop, remove or recreate `jnotes-debug-db`, `jnotes-debug-pdf` or `jnotes-debug-ollama`, and never run a whole-file `docker compose up` on `docker-compose.debug.yml`.

1. **Build and format**
   - `dotnet build JNotes.slnx`: no warnings or errors.
   - `dotnet format JNotes.slnx --verify-no-changes`: clean.
2. **Focused tests**
   - `dotnet test tests/JNotes.Tests --filter "FullyQualifiedName~JsonContractTests|FullyQualifiedName~NoteServiceTests"`
   - `dotnet test tests/JNotes.ApiTests --filter "FullyQualifiedName~NotesApiTests|FullyQualifiedName~ClientContractTests|FullyQualifiedName~ApiClientSessionChangeTests|FullyQualifiedName~ApiAuthTests|FullyQualifiedName~ImageApiTests|FullyQualifiedName~ApiErrorMapperTests"`
   - All green. Report which way the two `JsonContractTests` pins went.
3. **Full suites**
   - `dotnet test JNotes.slnx`: green, with the UI tests Skipped.
   - `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests --filter "FullyQualifiedName~BootFailureTests"`, then the whole UI suite with `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests`. `EditorTests`, `SessionLossTests` and `CreateNoteTests` must stay green.
4. **Scratch instance** (throwaway database and folder; never the `jnotes` database or `App_Data`):
   ```
   S=$(mktemp -d); POSTGRES_HOST=localhost POSTGRES_DB=jnotes_scratch_review POSTGRES_USER=jnotes POSTGRES_PASSWORD=jnotes NOTES_PATH=$S/notes DATA_PROTECTION_KEYS_PATH=$S/keys ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5199 OLLAMA_URL= dotnet run --project src/JNotes.Web --no-launch-profile
   ```
   Open http://localhost:5199/setup and create admin `admin` / `admin@example.com` / `Test1234`. In Administration, add a Member `bob` and reset his password.
   - **Boot retry (F5):**
     1. In Chrome DevTools → Network → "Block request URL", block `/api/session` and reload `/`.
     2. After about 3 s, expect "JNotes couldn't reach the server." with a Retry button and no endless "Loading JNotes…". The console shows warnings only, apart from the blocked-request lines.
     3. Unblock and click Retry: the notes list loads.
   - **User switch (F2):**
     1. Tab A, signed in as admin: open `/notes/new` and type a title, but don't save.
     2. Tab B, same browser: open `/login` and sign in as bob.
     3. Tab A: click Save. Expect a "Leave site?" prompt, because the draft has content.
     4. Choose **Stay**, then click Save again. Still nothing is created.
     5. Choose **Leave**. You land on `/login?returnUrl=%2Fnotes%2Fnew`.
     6. In tab B, bob's All Notes must **not** contain the title.
   - **Editor dispose race (F5):** open a note's `/notes/{id}/edit` and immediately click "All Notes" several times in quick succession. Expect no console errors and no `#blazor-error-ui`.
   - **Cleanup:** stop the app, run `rm -rf $S`, then `docker exec jnotes-debug-db dropdb -U jnotes jnotes_scratch_review` (drops only the scratch database).
5. **Docker and package checks** (from the review's manual list; verification only, nothing to fix here):
   - `docker compose up --build` using the main `docker-compose.yml`, not the debug file.
   - Then `curl -sI -H "Accept-Encoding: br" http://localhost:<port>/_framework/blazor.web.js` (and the same for `/_framework/dotnet.js` and one `*.wasm` from the page's network list): each must show `content-encoding: br`.
   - Confirm that every 11.0.0 package and the `sdk:11.0`/`aspnet:11.0` images restore and pull.
   - Optionally, check typing latency on a very large note.

## Risks and edge cases
- **Owner autosave cost.** Every owner autosave now reads and parses the file once more to get `CreatedAt` (debounced at about 800 ms, so this is acceptable). A trashed-in-between note now 404s instead of being silently recreated. This is intended, and the editor's existing `NoteNotFoundException` handling covers it.
- **JSON binding failures.** A missing `title`/`body` or a non-numeric bogus scope string still fails at binding, before endpoint filters run. That gives a framework 400 without `code`. In Development, `RouteHandlerOptions.ThrowOnBadRequest` may make it an HTML developer page (UNVERIFIED). Not addressed here; see Open questions.
- **Mixed-identity synthetic 401.** The browser is redirected to `/login` while another user is signed in. The login page shows the form (it doesn't redirect authenticated users), so the user can choose who to be. Alice's unsaved draft is lost unless she chooses "Stay" and copies it.
- **`RefreshIfSameUserAsync` behaviour.** It keeps the stale token when the identity changed, so in a cancelled-redirect tab every write keeps failing, by design. The time-zone and PDF flags aren't refreshed in that case.
- **Boot script.** If `boot-failure.js` itself can't load (server fully down at first load), the placeholder stays as it is. Nothing worse than today. The `JSException` is caught.
- **Endpoint enumeration.** It depends on `EndpointDataSource` resolving to the composite of all route builders. The sanity test guards against an empty or vacuous set. A future endpoint whose body DTO can't bind `{}` would make the antiforgery test fail with a binding 400. Extend the helper per route if that happens.
- **Chunked-upload test.** TestServer must not set `Content-Length` for a non-seekable `StreamContent`; the precondition assertion catches it if it does. The body is exactly `MaxBytes + 1`, so the server consumes it fully before throwing (no client-side abort).
- **Same class, left alone.** `SetShareRequest.Permission` accepts an undefined integer too (stored as the enum name, harmless in practice). It is left out of scope.

## Open questions
- **F4, documentation only versus narrowing `ApiResults.InvalidOperation`.** Recommended default: documentation plus the guard test only, as planned (least invasive). Optional hardening for later: give Core's user-facing `InvalidOperationException`s a dedicated exception type and map that.
- **Malformed-JSON 400 shape.** Should a binding failure on `/api` also answer a JSON `validation` problem (for example via `RouteHandlerOptions.ThrowOnBadRequest = false` plus a problem-details writer)? Recommended default: not in this change; record it as a follow-up.

## Out of scope
- **F3** (security stamp in cookie claims, re-authentication before an OIDC-only account sets a password, signing other sessions out on password change). This is documented, accepted behaviour. **Recommended follow-up:** add a security stamp or password-hash version claim checked in `CookiePrincipalValidator`, and require a fresh OIDC sign-in before "set password".
- Dockerfile, package versions and compose files: manual checks only (above).
- Rate limiting on `/api/account/password` or `/login`, and the undefined `Permission` value on shares.
- Any change to `JNotesJsonContext` options (`RespectNullableAnnotations` etc.) or to DTO shapes. No new DTOs are added.
- The debug containers and the user's `jnotes` database.
