# Plan: Move the JNotes UI (notes, layout, account pages) to Blazor WebAssembly over a same-origin cookie-authenticated REST API

## Goal / Summary
The notes UI is rewritten to run in the browser, and `/settings` (Administration) stays on Blazor Server. That covers list, search, view, editor, trash, Shared with Me, the sharing dialog, the layout and sidebar, My Account and Change Password. WASM can't reach PostgreSQL or the notes folder, so a private REST API under `/api` in `JNotes.Web` becomes the seam between the browser and Core. A new `JNotes.Contracts` assembly holds the DTOs and the page-facing service interfaces. `JNotes.Client` re-implements those interfaces over `HttpClient`, so page code barely changes. Core keeps every access check, and the client is untrusted. Delivery is three phases on `feature/wasm-ui`, and each phase builds, passes tests, and can be checked in a browser.

## Context found (verified)
- Solution `JNotes.slnx`: `src/JNotes.Core`, `src/JNotes.Web`, `tests/JNotes.Tests`, `tests/JNotes.UiTests`. `Directory.Build.props` sets net10.0, nullable and `EnforceCodeStyleInBuild`.
- **Stale build output from an earlier attempt** exists with no sources: `src/JNotes.Contracts/{bin,obj}`, `src/JNotes.Client/{bin,obj}`, `src/JNotes.Markdown/{bin,obj}`, `tests/JNotes.ApiTests/{bin,obj}`, and `src/JNotes.Web/bin/Release/net10.0/JNotes.Client.*`. Delete it before creating the projects (stale `project.assets.json` confuses restore).
- `src/JNotes.Web/Program.cs`:
  - Cookie auth (`LoginPath=/login`, `OnValidatePrincipal = CookiePrincipalValidator.ValidateAsync`), optional OIDC.
  - `AddScoped<AuthenticationStateProvider, JNotesRevalidatingAuthenticationStateProvider>`, `AddMudServices()`, `AddRazorComponents().AddInteractiveServerComponents()`.
  - Setup-redirect middleware (`isAsset` = has extension or `/_blazor`), `UseStatusCodePagesWithReExecute("/not-found")`, `UseAntiforgery()`.
  - Endpoints: `GET /images/{fileName}`, `GET /notes/{noteId:guid}/images/{fileName}`, optional `MapNotePdfExport()` (`Export/NotePdfEndpoints.cs`, the extension-method pattern to mirror), `POST /logout` (binds no form, so it does no antiforgery validation today), `GET /login/oidc`.
- `Components/App.razor` picks the render mode per request from `HttpContext`: `null` for `/login` and `/setup`, otherwise `InteractiveServer` (prerendered). `Routes.razor` uses `AuthorizeRouteView` with `DefaultLayout=MainLayout`, `NotFoundPage=Pages.NotFound`, `FocusOnNavigate h1`.
- Pages and what they inject:
  - `NoteList`, `SharedWithMe`, `Trash`: `INoteService`, `IAppTimeZoneProvider` (+`IDialogService` for Trash).
  - `NoteView`: `INoteService`, `INoteSharingService`, `IOptions<PdfExportOptions>`.
  - `NoteEditor`: `INoteService`, `IAppTimeZoneProvider`, `IDialogService`.
  - `Account`: `IUserRepository`, `IUserManagementService`, `ICurrentUserContext`.
  - `ChangePassword`: `IUserRepository`, `ICurrentUserContext`. **The 8-character password rule is enforced only in the page.**
  - `Settings` (`[Authorize(Roles=Admin)]`): many Core services, `AutoTagStatus`, `UpdateProfileAsync`, `DeleteUserAsync`, `NavigateTo("/settings", forceLoad:true)`.
  - `NotFound`, `AccessDenied`: `[AllowAnonymous]`.
  - `Error`: cascading `HttpContext`.
- Layout: `MainLayout` injects `IBrowserViewportService`, `AuthenticationStateProvider`, `IUserRepository`, `ICurrentUserContext`, `INoteService`, and refreshes Recent on every `LocationChanged`. `NavMenu` searches by programmatic `NavigateTo("/?q=…")`. `AccountMenu` and `RecentNotes` inject nothing. `AuthLayout` is static-only. `MainLayout.razor.css` and `ReconnectModal.razor(.css/.js)` are the only scoped assets.
- Components (`Components/Notes`):
  - `TextNoteEditor` injects `IImageService` and uploads over the circuit (`IBrowserFile`, or an `IJSStreamReference` from `wwwroot/js/image-paste.js`).
  - `MarkdownPreview` injects `IMarkdownRenderer` and calls `wwwroot/js/mermaid-preview.js`. `MarkdownToolbar` calls `wwwroot/js/markdown-toolbar.js`.
  - `TagInput` and `NoteSharePanel` use delegates. `AutosaveDebouncer.cs` is internal.
- `INoteService` (`Core/Notes/INoteService.cs`) includes the server-only `OpenImageAsync` (returns `ImageContent(Stream, ContentType)`, defined in `Core/Storage/IImageStore.cs`). Its callers are Program.cs, `NoteExportService.cs:51` and `NoteSharingTests`.
- `IImageService` has `SaveAsync` plus the server-only `OpenAsync`. `INoteSharingService` is entirely page-facing.
- **Existing Core gap:** `UserManagementService.UpdateProfileAsync` only refuses a Member's email change when `email is not null && email != target.Email`. A Member who sends `null` therefore **clears** their email. It's unreachable through the UI today, but plain HTTP would reach it.
- Markdown: `Core/Serialization/{IMarkdownRenderer, MarkdownRenderer, ImageLinkMarkdownExtension, MermaidMarkdownExtension, MermaidCodeBlockRenderer, PdfMarkdownRenderer}.cs`. `MarkdownRenderer.CreateBaseBuilder()` is `internal` and used by `PdfMarkdownRenderer`. Markdig 1.3.2 is referenced by Core. No `InternalsVisibleTo` exists anywhere.
- `AppTimeZoneProvider` resolves `JNotesOptions.TimeZoneId` and falls back to UTC.
- Migrations don't reference `JNotes.Core.Sharing`/`Models`/`Notes`/`Images`/`Users` types (grep came back empty), so moving the enums and records needs **no new migration**.
- UiTests:
  - `UiSession.GotoInteractiveAsync` waits for the `/_blazor` websocket.
  - Every test fails on console errors, failed requests or 4xx/5xx. The default allow-list has `requestfailed .* net::ERR_ABORTED`.
  - `UiAppFixture` sets env vars under a lock (including `ASPNETCORE_APPLICATIONNAME`) and signs in through `/login`, then expects the "New Note" link.
  - `NewNoteButtonTests` expects `/notes/new/text` to return a **404 document** with a "Not Found" h1.
- Dockerfile restores `src/JNotes.Web` after copying the csproj files only, and publishes without `--no-restore`. The CI reusable workflow `.github/workflows/build-test.yml` runs `dotnet test JNotes.slnx` with a PostgreSQL service.
- Verified in the .NET 10 `Router.Refresh` source: an **intercepted link to a route the router doesn't know forces a full browser load** (`NavigateTo(_locationAbsolute, forceLoad: true)`). Programmatic navigation to an unknown route renders NotFound instead. The render-mode boundary design below relies on this.

## Decisions

| # | Topic | Decision | Why |
|---|---|---|---|
| D1 | Render modes | `App.razor` picks per request: **static SSR** for `/login`, `/setup`, `/Error`; **`InteractiveServerRenderMode(prerender:false)`** for `/settings` (and `/account*` during Phase 2 only); **`InteractiveWebAssemblyRenderMode(prerender:false)`** for everything else, including `/not-found`. | One global router per page load. Prerender off avoids double data loads and server-side execution of client pages. It also means "`.mud-layout` exists" is a reliable "interactive" signal in both modes. |
| D2 | Shared layout | `Routes`, `MainLayout`, `NavMenu`, `AccountMenu`, `RecentNotes`, `RedirectToLogin`, `JNotesTheme` move to `JNotes.Client` and are **dual-mode**: the same component runs in WASM and inside `/settings`' Server circuit. They may inject only services registered on **both** sides: `INoteService`, `IAccountService`, `AuthenticationStateProvider`, `NavigationManager`, `IBrowserViewportService`, `ILogger<>`, `RouteAssemblies`. | One sidebar and one widget. The interfaces live in Contracts: Core implements them on the server and `Http*` classes implement them in the browser. |
| D3 | Routers per mode | `Routes.razor` takes `AppAssembly`/`AdditionalAssemblies` from an injected `RouteAssemblies` record. WASM registers `(Client assembly, [])`. Web registers `(Web assembly, [])`, so the Server-mode router only knows Settings/Login/Setup/Error (and Account in Phase 2). | A link from Settings to `/` is unknown to the Server router and gets force-loaded into WASM; a link from WASM to `/settings` is force-loaded into the Server circuit. Nothing ever renders in the wrong mode. Endpoint routing still registers all pages (`AddAdditionalAssemblies`). |
| D4 | Cross-mode programmatic navigation | Rule: a programmatic `NavigateTo` whose target may live in the other mode passes `forceLoad: RendererInfo.Name != "WebAssembly"`. Today that's only `NavMenu`'s search. | Programmatic navigation to an unknown route renders NotFound rather than force-loading. |
| D5 | Markdown rendering | **Client-side**: a new `JNotes.Markdown` assembly (Markdig only) shared by Client and Core. | Per-keystroke preview over HTTP is unacceptable. The same pipeline object runs in the same origin, so the `DisableHtml`, escaped-mermaid and image-rewrite properties are unchanged (an attacker controls only their own browser). The renderer tests keep running against the same assembly. |
| D6 | Contracts | New `JNotes.Contracts` with **no package references**: DTOs, page-facing interfaces, the exceptions the client re-throws, pure helpers the client needs, and the JSON source-gen context. New namespaces `JNotes.Contracts.{Notes,Sharing,Images,Users,Time,Api}`, imported via csproj `<Using>` items in Core, Web, Tests and UiTests to keep churn small. | WASM can't reference Core (EF/Npgsql). |
| D7 | Server-only members | `OpenImageAsync` leaves `INoteService` and moves to a Core-only `INoteImageReader` that `NoteService` also implements. `IImageService` (Core) extends the new Contracts `IImageUploadService { SaveAsync }`. | No `NotSupportedException` stubs on the client. |
| D8 | Current user in the API | Endpoints resolve the existing `ICurrentUserContext` (`AuthenticatedCurrentUserContext`) per request. `HttpContext` always exists in a request scope, so **the gotcha doesn't apply to the API**; it now applies only to the Server-mode tree (Settings plus the dual-mode layout in that circuit). | No new mechanism. Core stays the authority. |
| D9 | Account | New Contracts `IAccountService` (Get/UpdateMyProfile/ChangeMyPassword) with a Core `AccountService` (implicit current user). The password length (`PasswordRules.MinLength = 8`) and current-password verification move **into Core**. Fix the Member-email-null gap in `UserManagementService`. | Rules that were UI-only must be enforced server-side once they are HTTP-reachable. |
| D10 | Client auth state | `GET /api/session` (anonymous allowed) returns identity, the antiforgery request token, the time zone id and the PDF flag. It is loaded **before** `RunAsync()` in the Client `Program.cs`. `SessionAuthenticationStateProvider` builds the `NameIdentifier`/`Name`/`Role` claims. | Works without prerender and without `PersistentComponentState`. |
| D11 | Revalidation | **Kept:** `CookiePrincipalValidator` now runs on **every** `/api` request, which is stronger than the old timer. **Kept:** `JNotesRevalidatingAuthenticationStateProvider` for the Server circuits. **WASM:** any 401 triggers a full-load redirect to `/login?returnUrl=…`. No client timer: every data action is an HTTP request the validator sees, and `/settings` authorizes server-side anyway. | |
| D12 | CSRF | Cookie auth now carries state-changing JSON endpoints, so: `AddAntiforgery(o => o.HeaderName = "X-CSRF-TOKEN")`; `/api/session` returns `IAntiforgery.GetAndStoreTokens(ctx).RequestToken`; an `/api` group endpoint filter calls `ValidateRequestAsync` for every non-GET/HEAD/OPTIONS request (400 `antiforgery` on failure); the client sends the header and, on `antiforgery`, refreshes the session and retries once. No CORS is enabled, and cookies stay SameSite=Lax (the default). | Defence in depth. The header plus same-origin covers JSON and raw-body uploads. |
| D13 | API 401s | Cookie `OnRedirectToLogin`/`OnRedirectToAccessDenied` return **401/403 with no redirect** for `/api/*`. Status-code pages are disabled for `/api/*`. All `/api` responses get `Cache-Control: no-store`. | Avoids 302-to-HTML and the `/not-found` re-execution. |
| D14 | Images | Upload is a **raw body** POST (`application/octet-stream`, ≤10 MB) to `/api/images` (owner) or `/api/notes/{id}/images` (Edit recipient, into the owner's folder). Core still validates magic bytes and the cap while streaming. The GET image routes are unchanged. Paste still uses `DotNet.createJSStreamReference` (works in WASM); the bytes are buffered in memory (≤10 MB) so a CSRF retry can resend them. | No multipart parsing, no form antiforgery coupling, and the SignalR 32 KB limit is gone. |
| D15 | Autosave | Keep the debouncers, save gate, `SwapNoteAsync`, `_noteGeneration` and `_accessLost` logic. Change: the owner adopts only `UpdatedAt` from a save response, and recipients adopt Title/Tags/UpdatedAt (replaces the `ReferenceEquals` test). Add `NavigationLock ConfirmExternalNavigation` while unsaved or saving, plus a `visibilitychange→hidden` flush. Accept and document that closing a tab within the 800 ms window, if the user overrides the browser prompt, loses those keystrokes. Last-writer-wins is unchanged. | A circuit used to flush on teardown; WASM can't. |
| D16 | Build/size | Default WASM settings: trimming on publish, no AOT, no `wasm-tools` workload, precompressed assets via `MapStaticAssets`. JSON via source generation (`JNotesJsonContext`) for trim safety. | |
| D17 | Static assets | `wwwroot` (css/js/lib/img) **stays in Web**. WASM imports `./js/*.js` from the same origin. `JNotes.Web.styles.css` bundles the Client's scoped CSS. | No duplication, and PDF export still reads Web's `WebRootFileProvider`. |
| D18 | `/Error` | Static SSR with `@layout AuthLayout`. | An error page must not depend on WASM booting or on running the interactive layout statically. |

## Architecture

```
JNotes.Contracts  (no packages)  <-  JNotes.Markdown (Markdig)
      ^       ^                         ^       ^
      |       +---- JNotes.Client ------+       |      (Microsoft.NET.Sdk.BlazorWebAssembly; MudBlazor)
      |                  ^                      |
JNotes.Core (EF/Npgsql/YamlDotNet) -------------+
      ^                  |
JNotes.Web (Server: API + static SSR + /settings circuit; references Core AND Client)
Tests: JNotes.Tests -> Core | JNotes.ApiTests (new) -> Web, Client | JNotes.UiTests -> Web
```

Request flows:
- **WASM page.** `GET /notes/{id}` → server endpoint authorization (`[Authorize]` metadata → 302 `/login` if anonymous) → App.razor emits a WASM marker (no prerender) → `blazor.web.js` boots the runtime → Client `Program` loads `/api/session` → Router (Client assembly) → `NoteView` → `HttpNoteService.GetWithAccessAsync` → `GET /api/notes/{id}` (cookie) → cookie middleware runs `CookiePrincipalValidator` → endpoint → Core `NoteService` (`ICurrentUserContext` from the request principal) → JSON.
- **Settings.** `GET /settings` → Admin-role endpoint authorization → InteractiveServer marker → circuit → Router (Web assembly) → `Settings`, inside the Client-assembly `MainLayout`, whose `INoteService`/`IAccountService` resolve to Core.

## Steps

### Phase 1: Contracts, Markdown, API and client services (UI still Blazor Server, behaviour unchanged)

1. **Clean.** Delete `src/JNotes.Contracts/`, `src/JNotes.Client/`, `src/JNotes.Markdown/`, `tests/JNotes.ApiTests/` (they contain only bin/obj), plus `src/JNotes.Web/bin` and `src/JNotes.Web/obj`.

2. **Create `src/JNotes.Contracts/JNotes.Contracts.csproj`** (`Microsoft.NET.Sdk`, no PackageReferences except `Microsoft.CodeAnalysis.BannedApiAnalyzers` 5.6.0 set up as in Web). Add `BannedSymbols.txt` banning `T:System.IO.File`, `T:System.IO.Directory`, `T:System.IO.FileStream`.

3. **Move types with `git mv` and change the namespace.** Fix doc-comment `cref`s to match.

   | From (Core) | To (Contracts) |
   |---|---|
   | `Models/Note.cs` | `Notes/Note.cs` (`JNotes.Contracts.Notes`) |
   | `Notes/{INoteService, NoteSummary, NoteSearchQuery (incl. NoteListScope), TrashedNoteSummary, NoteGroup, NoteGrouping, NoteSaveScope, TagList}.cs` | `Notes/` |
   | `Storage/NoteNotFoundException.cs` | `Notes/` |
   | `Sharing/{INoteSharingService, NoteAccess, NoteAccessLevel, NoteWithAccess, NoteShareEntry, NoteSharePermission, ShareRecipientCandidate, SharedNoteInfo, NoteAccessDeniedException}.cs` | `Sharing/` |
   | `Images/{ImageFormat (incl. ImageType), ImageLinks, UnsupportedImageException, ImageTooLargeException}.cs` | `Images/` |
   | `Users/{DuplicateEmailException, InvalidEmailException}.cs` | `Users/` |
   | `Time/IAppTimeZoneProvider.cs` | `Time/` |

   - Remove `OpenImageAsync` from the moved `INoteService`.
   - Staying in Core: `NoteShareGrant`, `INoteShareRepository`, `ImageContent`, `UserInitials`, `UserDisplayName`, `UserValidation`, `UserRole`, `UserAccount`, `AppTimeZoneProvider`.

4. **New Contracts files.**
   - `Images/IImageUploadService.cs`: `Task<string> SaveAsync(Stream content, CancellationToken cancellationToken = default);`
   - `Users/IAccountService.cs`:
     - `Task<MyAccount?> GetMyAccountAsync(CancellationToken ct = default);`
     - `Task UpdateMyProfileAsync(string? firstName, string? lastName, string? email, CancellationToken ct = default);`
     - `Task ChangeMyPasswordAsync(string? currentPassword, string newPassword, CancellationToken ct = default);`
   - `Users/MyAccount.cs`: `sealed record MyAccount(Guid Id, string Username, string? FirstName, string? LastName, string? Email, bool IsAdmin, bool HasPassword, string DisplayName, string Initials)`.
   - `Users/PasswordRules.cs`: `public const int MinLength = 8;`
   - `Users/IncorrectPasswordException.cs` ("Current password is incorrect.").
   - `Users/PasswordPolicyException.cs(string message)`.
   - `Api/ApiDtos.cs`:
     - `SessionInfo(bool IsAuthenticated, Guid? UserId, string? Username, string? Role, string? AntiforgeryToken, string TimeZoneId, bool PdfExportEnabled)`
     - `CreateNoteRequest(string Title, IReadOnlyList<string> Tags, string Body)`
     - `AutosaveNoteRequest(Note Note, NoteSaveScope Scope)`
     - `ImageUploadResult(string FileName)`
     - `SetShareRequest(NoteSharePermission Permission)`
     - `UpdateProfileRequest(string? FirstName, string? LastName, string? Email)`
     - `ChangePasswordRequest(string? CurrentPassword, string NewPassword)`
     - `ApiProblem(int Status, string? Title, string? Detail, string? Code)`
   - `Api/ApiErrorCodes.cs`: `note_not_found, note_access_denied, unsupported_image, image_too_large, duplicate_email, invalid_email, invalid_operation, incorrect_password, password_policy, validation, save_conflict, antiforgery, account_not_found, server_error`.
   - `Api/ApiHeaders.cs`: `Antiforgery = "X-CSRF-TOKEN"`.
   - `Api/ApiRoutes.cs`: relative-URL builders (no leading slash) for the client, e.g. `Note(Guid id) => $"api/notes/{id}"`.
   - `Api/JNotesJsonContext.cs`: `[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, UseStringEnumConverter = true)]` with `[JsonSerializable]` for every DTO, `Note`, `NoteWithAccess`, the `IReadOnlyList<>`/`List<>` of `NoteSummary`, `TrashedNoteSummary`, `NoteShareEntry`, `ShareRecipientCandidate`, `string[]`, `MyAccount`, `ApiProblem`.

5. **Create `src/JNotes.Markdown/JNotes.Markdown.csproj`** referencing Contracts and `Markdig` 1.3.2 (remove Markdig from Core's csproj; Core gets it transitively). Copy Contracts' banned-symbol setup.
   - `git mv` `IMarkdownRenderer`, `MarkdownRenderer`, `ImageLinkMarkdownExtension`, `MermaidMarkdownExtension` and `MermaidCodeBlockRenderer` to namespace `JNotes.Markdown`.
   - Make `CreateBaseBuilder()` **public**, with a doc comment saying it exists for `PdfMarkdownRenderer`.
   - Keep the `Markdig.Renderers.IMarkdownRenderer` full qualification.
   - `PdfMarkdownRenderer` stays in Core.

6. **Core changes.**
   - csproj: ProjectReferences to Contracts and Markdown, plus `<Using Include="JNotes.Contracts.Notes" />` (and `.Sharing`, `.Images`, `.Users`, `.Time`, and `JNotes.Markdown`). Delete every `using JNotes.Core.Models;`, since that namespace becomes empty.
   - `Notes/INoteImageReader.cs` (new, Core): `Task<ImageContent?> OpenImageAsync(Guid noteId, string fileName, CancellationToken ct = default);`. `NoteService : INoteService, INoteImageReader`.
   - `Images/IImageService.cs`: `public interface IImageService : IImageUploadService` (keeps `OpenAsync`).
   - `Users/AccountService.cs` (new, scoped, injects `ICurrentUserContext`, `IUserRepository`, `IUserManagementService`):
     - Get: maps `UserAccount` → `MyAccount`, using `UserInitials.Compute` and `FirstName ?? Username`. Returns null if the user is gone.
     - Update: delegates to `UpdateProfileAsync(me, me, …)`.
     - ChangeMyPassword: throws `PasswordPolicyException` if the length is below `PasswordRules.MinLength`; if `PasswordHash` is set, `VerifyPasswordAsync(username, current ?? "")`, throwing `IncorrectPasswordException` when it returns null; then `SetPasswordAsync`.
   - `Users/UserManagementService.cs`: change the Member email guard to `if (!requesterIsAdmin && !string.Equals(email, target.Email, StringComparison.Ordinal)) throw new InvalidOperationException("Only an admin can change your email.");`.
   - `Export/NoteExportService.cs`: inject `INoteImageReader` for the line-51 call.
   - `ServiceCollectionExtensions.cs`:
     - `AddScoped<NoteService>()`, then forward `INoteService` and `INoteImageReader` to it (`sp => sp.GetRequiredService<NoteService>()`).
     - `AddScoped<IImageUploadService>(sp => sp.GetRequiredService<IImageService>())`.
     - `AddScoped<IAccountService, AccountService>()`.
     - Update the class doc comment.

7. **Web (UI untouched in behaviour).**
   - csproj: the same `<Using>` items. In `Components/_Imports.razor` remove `@using JNotes.Core.Models` and add `@using JNotes.Markdown`.
   - New `src/JNotes.Web/Api/` (internal static classes, `MapJNotesApi(this IEndpointRouteBuilder)` style like `NotePdfEndpoints`):
     - `ApiEndpoints.cs`: `var api = app.MapGroup("/api").RequireAuthorization().AddEndpointFilter<ApiExceptionFilter>().AddEndpointFilter<ApiAntiforgeryFilter>();` then calls into `SessionEndpoints`, `AccountEndpoints`, `NoteEndpoints`, `TrashEndpoints`, `SharingEndpoints`, `ImageUploadEndpoints`.
     - `ApiErrorMapper.cs` (pure static `(int Status, string Code)? Map(Exception)`, used by the filter).
     - `ApiExceptionFilter.cs`:
       - mapped domain exception → `Results.Problem(statusCode, detail: ex.Message, extensions: {code})`;
       - `OperationCanceledException` while `RequestAborted` → `Results.Empty`;
       - anything else → log Error and return 500 `server_error` with the generic detail "An unexpected error occurred.";
       - always sets `Cache-Control: no-store`.
     - `ApiAntiforgeryFilter.cs`.
   - `Program.cs`:
     - `AddAntiforgery(o => o.HeaderName = ApiHeaders.Antiforgery)` and `AddProblemDetails()`.
     - `ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, JNotesJsonContext.Default))`.
     - Cookie `Events.OnRedirectToLogin`/`OnRedirectToAccessDenied`: for `/api` set 401/403 and return; otherwise `Response.Redirect(ctx.RedirectUri)`.
     - Right after `UseStatusCodePagesWithReExecute`: `app.Use((ctx, next) => { if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Features.Get<IStatusCodePagesFeature>()!.Enabled = false; return next(ctx); });`
     - Setup middleware: let `/api` through, like assets.
     - `app.MapJNotesApi()` after `MapRazorComponents`.
     - Do **not** add any admin, user-management, settings, reconcile or image-cleanup endpoint.
   - Endpoint specifics: see the endpoint table. Endpoint-local catches:
     - `InvalidOperationException` → 400 `invalid_operation` (profile, share).
     - `IOException` → 409 `save_conflict` with the generic detail "Someone else saved this note at the same moment. Try again." (`PUT /api/notes/{id}` only).
     - Route id ≠ body `Note.Id` → 400 `validation`.
     - Blank title on create → 400 `validation`.
     - `limit < 1` → 400.
     - Uploads: `Content-Length > ImageFormat.MaxBytes` → 413 before reading; pass `HttpRequest.Body` to Core.

8. **Create `src/JNotes.Client/JNotes.Client.csproj`** (`Microsoft.NET.Sdk.BlazorWebAssembly`).
   - Properties: `NoDefaultLaunchSettingsFile=true`, `StaticWebAssetProjectMode=Default`, `BlazorDisableThrowNavigationException=true`.
   - PackageReferences: `Microsoft.AspNetCore.Components.WebAssembly` 10.0.12, `Microsoft.AspNetCore.Components.Authorization` 10.0.12, `MudBlazor` 9.10.0, BannedApiAnalyzers.
   - ProjectReferences: Contracts, Markdown. **Never Core.**
   - `BannedSymbols.txt`: File, Directory, FileStream, plus `T:System.Net.Http.IHttpClientFactory` with the reason "WASM handler scopes don't see the app's NavigationManager; inject JNotesApiClient".
   - Phase 1 contents (no pages yet):
     - `Program.cs`: `WebAssemblyHostBuilder.CreateDefault(args)` → `AddMudServices()` → `AddJNotesClient()` → `var host = builder.Build(); await host.Services.GetRequiredService<ClientSession>().LoadAsync(); await host.RunAsync();`
     - `ClientServiceCollectionExtensions.AddJNotesClient(this IServiceCollection, Uri baseAddress)`: registers a scoped `HttpClient { BaseAddress }`, `ClientSession`, `IUnauthorizedHandler` → `NavigationUnauthorizedHandler`, `JNotesApiClient`, `INoteService` → `HttpNoteService`, `INoteSharingService` → `HttpNoteSharingService`, `IImageUploadService` → `HttpImageUploadService`, `IAccountService` → `HttpAccountService`, `IAppTimeZoneProvider` → `SessionTimeZoneProvider`, `IMarkdownRenderer` → `MarkdownRenderer` (singleton), and `AddAuthorizationCore()`, `AddCascadingAuthenticationState()`, `AuthenticationStateProvider` → `SessionAuthenticationStateProvider`.
     - `Api/JNotesApiClient.cs`:
       - JSON through `JNotesJsonContext`; non-GET requests add the `X-CSRF-TOKEN` header from `ClientSession`;
       - on 401 → `IUnauthorizedHandler.OnUnauthorized()` then throw `ApiException`;
       - on `antiforgery` → `ClientSession.RefreshAsync()` and retry once (content built from a `Func<HttpContent>`);
       - maps `ApiProblem.Code` to exceptions: `note_not_found` → `NoteNotFoundException(noteId)`, `note_access_denied` → `NoteAccessDeniedException(noteId, detail)`, `unsupported_image`/`image_too_large` → the matching exceptions, `duplicate_email` → `DuplicateEmailException`, `invalid_email` → `InvalidEmailException`, `invalid_operation` → `InvalidOperationException(detail)`, `incorrect_password`/`password_policy` → the new exceptions, `save_conflict` → `IOException(detail)`, anything else → `ApiException(status, code, detail)`.
     - `Api/ApiException.cs`, `Api/IUnauthorizedHandler.cs`, `Api/NavigationUnauthorizedHandler.cs` (`NavigateTo($"/login?returnUrl={Uri.EscapeDataString(nav.ToBaseRelativePath(nav.Uri))}", forceLoad: true)`).
     - `Api/Http{Note,NoteSharing,ImageUpload,Account}Service.cs`: `HttpImageUploadService` copies the stream into a `byte[]` (≤ MaxBytes+1; anything larger throws `ImageTooLargeException`). `HttpNoteService.SaveImageAsync` posts to `api/notes/{id}/images`. `GetAsync` returns `GetWithAccessAsync(...).Note`.
     - `Auth/ClientSession.cs`, `Auth/SessionAuthenticationStateProvider.cs`, `Time/SessionTimeZoneProvider.cs` (`FindSystemTimeZoneById(session.TimeZoneId)`, falling back to UTC with a logged warning).
   - The session endpoint sends an IANA id: if `!tz.HasIanaId`, use `TimeZoneInfo.TryConvertWindowsIdToIanaId`.

9. **`JNotes.slnx`**: add `src/JNotes.Contracts`, `src/JNotes.Markdown`, `src/JNotes.Client` and `tests/JNotes.ApiTests`.

10. **Tests project updates.** `tests/JNotes.Tests/JNotes.Tests.csproj` and `tests/JNotes.UiTests/JNotes.UiTests.csproj` get the same `<Using>` items. Remove `using JNotes.Core.Models;` (including `UiAppFixture.cs`). `NoteSharingTests` resolves `INoteImageReader` for `OpenImageAsync`. New tests are listed under "Tests to add or update".

11. **Dockerfile**: add `COPY` lines for `src/JNotes.Contracts/JNotes.Contracts.csproj`, `src/JNotes.Markdown/JNotes.Markdown.csproj` and `src/JNotes.Client/JNotes.Client.csproj` before the restore. Keep publish **without** `--no-restore`.

**Phase 1 acceptance**
- `dotnet build JNotes.slnx` and `dotnet format JNotes.slnx --verify-no-changes` are clean.
- `dotnet test JNotes.slnx` is green: JNotes.Tests, the new ApiTests, and UiTests skipped.
- `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests` is green with **no** changes to UiTests behaviour.
- The app looks and behaves exactly as before.

**Phase 1 tester checklist**
- Run the app against a throwaway DB and folder (see Manual verification). Sign in. Create, edit and autosave a note, share it, trash/restore/purge it, paste an image, render mermaid: everything works as before (still the Server circuit; the Network tab shows `/_blazor` websocket traffic).
- DevTools console on any signed-in page:
  - `await (await fetch('/api/session')).json()` → `isAuthenticated: true`, a non-empty `antiforgeryToken`, `timeZoneId` set.
  - `await fetch('/api/notes',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({title:'x',tags:[],body:''})})` → status 400, and the JSON body has `code:"antiforgery"`.
  - The same call with header `'X-CSRF-TOKEN': <token from session>` → 201, and the note appears in the list after reload.
- `curl -i http://localhost:5231/api/notes` (no cookie) → `401`, no `Location` header, and **not** an HTML page. `curl -i http://localhost:5231/api/session` → 200 with `"isAuthenticated":false`.
- As a Member (create one in Administration), in the console: PUT `/api/account/profile` with `{"firstName":null,"lastName":null,"email":null}` and the CSRF header → 400 `invalid_operation`. The email is still present in Administration.

### Phase 2: WASM layout and notes pages
1. **`src/JNotes.Web/JNotes.Web.csproj`**: add `Microsoft.AspNetCore.Components.WebAssembly.Server` 10.0.12 and a ProjectReference to `..\JNotes.Client\JNotes.Client.csproj`.

2. **Client scaffolding.**
   - `src/JNotes.Client/_Imports.razor`: Components (Authorization, Forms, Routing, Web), `Microsoft.AspNetCore.Authorization`, `Microsoft.JSInterop`, MudBlazor, all `JNotes.Contracts.*`, `JNotes.Markdown`, and `JNotes.Client.{Layout,Notes,Pages,Auth,Api,Theme,Routing}`.
   - `Routing/RouteAssemblies.cs`: `public sealed record RouteAssemblies(Assembly AppAssembly, IReadOnlyList<Assembly> AdditionalAssemblies);`. Register `new RouteAssemblies(typeof(Routes).Assembly, [])` in Client `Program.cs`.

3. **Move to Client with `git mv`, changing namespaces.**
   - `Web/Theme/JNotesTheme.cs` → `Client/Theme/`.
   - `Web/Components/Routes.razor` → `Client/Routes.razor`: `@inject RouteAssemblies Assemblies` with `AppAssembly="Assemblies.AppAssembly" AdditionalAssemblies="Assemblies.AdditionalAssemblies"`; the rest is unchanged.
   - `Web/Auth/RedirectToLogin.razor` → `Client/Auth/`.
   - `Web/Components/Layout/{MainLayout.razor, MainLayout.razor.css, NavMenu.razor, AccountMenu.razor, RecentNotes.razor}` → `Client/Layout/`.
   - `Web/Components/Notes/*` → `Client/Notes/`.
   - `Web/Components/Pages/{NoteList, NoteView, NoteEditor, Trash, SharedWithMe, NotFound, AccessDenied}.razor` → `Client/Pages/`.

4. **Adapt the moved code.**
   - `MainLayout`: replace `IUserRepository`/`ICurrentUserContext` with `@inject IAccountService AccountService`. After the `IsAuthenticated` check, `var me = await AccountService.GetMyAccountAsync(); if (me is not null) { _displayName = me.DisplayName; _initials = me.Initials; }`. `<img src="img/jnotes-logo.png">` may keep `@Assets[...]`. Everything else, including the Recent refresh logic, is unchanged.
   - `NavMenu.OnSearchKeyDown`: `NavigationManager.NavigateTo(target, forceLoad: RendererInfo.Name != "WebAssembly");` with a comment citing D4.
   - `NoteView`: drop `IOptions<PdfExportOptions>`, inject `ClientSession`, and use `Session.Current.PdfExportEnabled` (the server still unmaps the route when it's off).
   - `TextNoteEditor`: `@inject IImageUploadService ImageService`. Keep the `ImageTooLargeException` up-front check and the catch list. Replace the `IOException or UnauthorizedAccessException` catch with `ApiException` → "The image couldn't be saved. Please try again." (log a Warning). `ImageLinks` and `ImageFormat` now come from Contracts.
   - `NoteEditor`:
     - (a) In `SaveNowAsync`, replace the `ReferenceEquals` block with `if (_access is { IsOwner: false }) { _note.Title = saved.Title; _note.Tags = saved.Tags; } _note.UpdatedAt = saved.UpdatedAt;`. Without this the HTTP client, which always returns a new instance, would roll back title/tag typing done during the request.
     - (b) Render one `<NavigationLock OnBeforeInternalNavigation="ConfirmLeaveAsync" ConfirmExternalNavigation="ConfirmExternal" />` outside the `IsNew` block, with `ConfirmExternal => HasDraftContent || (!IsNew && !_accessLost && (_hasUnsavedChanges || _isSaving))`. `ConfirmLeaveAsync` already no-ops unless it's a draft with content.
     - (c) New `src/JNotes.Web/wwwroot/js/editor-lifecycle.js`: `export function attach(dotNetRef)` registers a `visibilitychange` listener that calls `dotNetRef.invokeMethodAsync('FlushPendingAsync')` when `document.visibilityState === 'hidden'`, and returns `{ dispose() }`. Attach it in `OnAfterRenderAsync(firstRender)` and dispose it in `DisposeAsync`. `[JSInvokable] public async Task FlushPendingAsync()`: if `!IsNew && !_accessLost && _hasUnsavedChanges`, cancel both debouncers and `await SaveNowAsync(NoteSaveScope.Metadata)`.
     - Keep `DisposeAsync`'s flush. It completes on in-app navigation because the runtime survives.
   - Remove `JSDisconnectedException` catches only where they become dead code in a WASM-only component. Keep them in dual-mode components.
   - `NotFound.razor`: drop `@layout MainLayout` if it's redundant (it's the default); keep `@page "/not-found"` and `[AllowAnonymous]`. `AccessDenied` is unchanged.
   - `Error.razor` (stays in Web): add `@layout AuthLayout`.

5. **`src/JNotes.Web/Components/PageRenderModes.cs`** (new, internal static):
   - `WebAssembly = new InteractiveWebAssemblyRenderMode(prerender: false)`, `Server = new InteractiveServerRenderMode(prerender: false)`.
   - `IComponentRenderMode? ForPath(PathString path)`: `/login`, `/setup`, `/Error` → `null`; `/settings`, `/account` → `Server` (`/account` is removed in Phase 3); anything else → `WebAssembly`.

6. **`App.razor`.**
   - `RenderModeForPage => PageRenderModes.ForPath(HttpContext.Request.Path)`.
   - Inside `<body>` before `<Routes>`: `@if (RenderModeForPage is not null) { <div class="jn-boot" role="status">Loading JNotes…</div> }`.
   - Render `<ReconnectModal />` only when `RenderModeForPage == PageRenderModes.Server`.
   - Add `@using JNotes.Client` so `<Routes>` resolves.
   - New `wwwroot/css/boot.css`, `@import`ed from `app.css`: `.jn-boot { padding: 2rem; color: var(--mud-palette-text-secondary, #aaa); } body:has(.mud-layout) .jn-boot { display: none; }`.

7. **Web `Program.cs`.**
   - `AddRazorComponents().AddInteractiveServerComponents().AddInteractiveWebAssemblyComponents();`
   - `builder.Services.AddSingleton(new RouteAssemblies(typeof(Program).Assembly, []));`
   - In Development: `app.UseWebAssemblyDebugging();`
   - `app.MapRazorComponents<App>().AddInteractiveServerRenderMode().AddInteractiveWebAssemblyRenderMode().AddAdditionalAssemblies(typeof(JNotes.Client.Routes).Assembly);`

8. **Web `_Imports.razor`**: add `@using JNotes.Client`, `JNotes.Client.Layout`, `JNotes.Client.Theme`, `JNotes.Client.Auth`; remove `JNotes.Web.Components.Notes` and `JNotes.Web.Theme`. `AuthLayout` and `Settings` keep compiling against the moved `JNotesTheme`/`MainLayout`.

9. **Delete** the now-empty Web folders and files (`Components/Notes/`, `Theme/`, the moved Layout and Pages files, `Auth/RedirectToLogin.razor`). `Settings.razor`, `Account.razor`, `ChangePassword.razor`, `Login.razor`, `Setup.razor`, `Error.razor`, `AuthLayout.razor`, `ReconnectModal.*` and `Auth/*.cs` stay.

10. **`Properties/launchSettings.json`**: add `"inspectUri": "{wsProtocol}://{url.hostname}:{url.port}/_framework/debug/ws-proxy?browser={browserInspectUri}"` to **both** profiles (keep them in sync).

11. **UiTests infrastructure.**
    - `UiSession.GotoInteractiveAsync`: replace the websocket wait with `await Page.GotoAsync(path); await Page.Locator(".mud-layout").WaitForAsync(new() { Timeout = 30_000 }); await Page.WaitForLoadStateAsync(LoadState.NetworkIdle);`. Update the doc comment: prerender is off in both interactive modes, so the layout exists only once a renderer is interactive.
    - `UiAppFixture.InitializeAsync`: `Assertions.SetDefaultExpectTimeout(15_000);` (the first WASM boot of a Debug build can exceed 5 s).
    - `SmokeTests`: add `/_framework/dotnet.js` to the asset loop. If .NET 10 fingerprints it under another name, use the exact name seen in the Network tab and note it.

12. **Dockerfile**: no new lines beyond Phase 1. Verify with a build (see Manual verification).

**Phase 2 acceptance**
- Build, format, `dotnet test` and the opt-in UiTests are all green, with the new UiTests from below.
- On `/`, `/notes/*`, `/trash`, `/shared` and `/not-found` the Network tab shows `_framework/*.wasm` and `/api/*` calls and **no** `/_blazor` websocket.
- `/settings` shows a `/_blazor` websocket and no `.wasm` downloads after the first load (they are browser-cached).
- The Docker image serves `_framework/blazor.web.js`, `dotnet.js` and at least one `.wasm` with `Content-Encoding: br` (or gzip).

**Phase 2 tester checklist (Chrome, DevTools open, "Disable cache" on for the first load only)**
1. Sign in. The URL becomes `/`, "Loading JNotes…" shows briefly, then the layout appears. Console: no errors. Record the first-load transferred size and time in the Network panel (Release/Docker build). Flag it if over 10 MB compressed.
2. Sidebar: All Notes, Shared with Me and Trash navigate client-side (no document request). Recent updates after opening and editing a note, then navigating.
3. Search: type a body word and press Enter → `/?q=…` shows results. Clear works.
4. New Note: Save with an empty title shows the inline error. Discard prompts when there's content. Save → view page.
5. Edit an existing note: type, "Unsaved changes" then "All changes saved". Change the title and add a tag, then keep typing in the title **while** a save is in flight (type fast): the title must not jump back. Close → the view shows the edit.
6. Type and press Cmd+R within under 1 s: the browser's "Leave site?" prompt appears. Cancel → it saves.
7. Image: Image button → pick a PNG → link inserted and preview shows it. Paste a screenshot (Cmd+Shift+Ctrl+4 on macOS) → inserted. Paste text copied from a web page that contains an image → pastes as text. Pick an 11 MB file → "Images can be at most 10 MB." Rename a `.txt` to `.png` → "Only PNG, JPEG…".
8. Mermaid: Flow → button inserts a diagram that renders. Edit the source and it re-renders without flashing. An invalid diagram shows the source with an error tint.
9. Sharing (two browsers, or a normal plus a private window, admin and a Member): share Can edit → the Member sees "Shared by … · Can edit" under Shared with Me, edits the body, and the admin sees it. The admin downgrades to View only → the Member's open editor shows "no longer available … NOT saved" on the next keystroke save. Leave works. A pasted image as the Edit recipient renders for both users.
10. Trash: Delete → Trash list → Restore → Delete forever.
11. Administration: the account menu → Administration does a **full page load** to `/settings` (document request in the Network tab; websocket opens). The sidebar there still shows Recent and Search. Searching from `/settings` lands on `/?q=…` running in WASM. A Recent link from `/settings` opens the note (full load).
12. Member: typing `/settings` → the access-denied page or the "not authorized" message, never the admin UI.
13. Mobile: 390×844 device emulation → the drawer opens from the menu button and closes after picking a nav item.
14. Session loss: in another window delete the Member, or change their role, as admin. In the Member's open tab, navigate or type → full redirect to `/login`.
15. Sign out from a WASM page and from `/settings` → `/login`.
16. `/notes/new/text` → the HTTP status is 404 and the "Not Found" heading shows.

### Phase 3: Account pages to WASM, cleanup, docs
1. `git mv` `Web/Components/Pages/{Account,ChangePassword}.razor` → `Client/Pages/`.
   - **Account:** `@inject IAccountService AccountService`. `OnInitializedAsync` loads `MyAccount`. `_canEditEmail = me.IsAdmin`. Save sends `email = _canEditEmail ? trimmed-or-null : me.Email` and calls `UpdateMyProfileAsync`. Keep the `DuplicateEmailException` and `InvalidOperationException` catches, add `InvalidEmailException`, and keep the `NavigateTo("/account", forceLoad: true)`.
   - **ChangePassword:** `_hasPassword = me.HasPassword`. Keep the client checks (`PasswordRules.MinLength`, mismatch) and call `ChangeMyPasswordAsync(_hasPassword ? current : null, new)`. Catch `IncorrectPasswordException` → "Current password is incorrect." and `PasswordPolicyException` → its message. Success → `NavigateTo("/account")`.
2. `PageRenderModes`: remove `/account` from the Server list. The Administration ↔ My Account links now cross modes and force-load by D3.
3. Cleanup:
   - Remove `AddSingleton<IMarkdownRenderer, MarkdownRenderer>()` from `AddJNotesCore` if grep shows no server consumer (tests construct `MarkdownRenderer` directly).
   - Prune unused usings in Web `_Imports.razor`.
   - Confirm with grep that Web has no `.razor` that injects `IMarkdownRenderer`, `IImageUploadService` or `ClientSession`.
4. UiTests: add `AccountTests` (see below).
5. Docs: see "Docs to update".

**Phase 3 acceptance**
- Build, format and all tests are green.
- `/account` and `/account/change-password` run in WASM (no websocket).
- Only `/settings` opens a circuit.
- The docs are updated.

**Phase 3 tester checklist**
1. My Account: change the first name and save → a full reload; the app-bar name and initials update.
2. As a Member the email field is disabled. As an Admin, changing the email to another account's email shows "already in use".
3. Change Password: a wrong current password shows the error; a 7-character password shows the error; a mismatch shows the error; success → `/account`. Sign out, then sign in with the new password.
4. Settings is still fully functional: add a user, reset a password, delete a user, Rescan Now, toggle the image-cleanup interval. Editing your own row as admin still force-reloads.
5. Docker: `docker compose up --build` (throwaway volume) → `curl -sI -H "Accept-Encoding: br" http://localhost:8080/_framework/blazor.web.js` shows 200 with `content-encoding: br`. Do the same for `/_framework/dotnet.js`. Then a browser smoke test of steps 1–5 from Phase 2.

## Endpoint table
All routes are under `/api`, require authentication (except `/api/session`), and validate `X-CSRF-TOKEN` on every non-GET request. The current user comes from the cookie principal through `ICurrentUserContext`, and Core performs the access checks.

| Verb | Route | Request | Response | Core call | Errors |
|---|---|---|---|---|---|
| GET | `/api/session` (anonymous) | – | `SessionInfo` | claims, `IAntiforgery`, `IAppTimeZoneProvider`, `PdfExportOptions.IsEnabled` | – |
| GET | `/api/account` | – | `MyAccount` | `IAccountService.GetMyAccountAsync` | 404 `account_not_found` |
| PUT | `/api/account/profile` | `UpdateProfileRequest` | 204 | `UpdateMyProfileAsync` | 400 `invalid_operation` / `invalid_email`, 409 `duplicate_email` |
| POST | `/api/account/password` | `ChangePasswordRequest` | 204 | `ChangeMyPasswordAsync` | 400 `incorrect_password` / `password_policy` |
| GET | `/api/notes?q=&tag=&scope=&limit=` | – | `NoteSummary[]` | `ListAsync` | 400 `validation` (limit < 1) |
| GET | `/api/notes/tags` | – | `string[]` | `GetDistinctTagsAsync` | – |
| GET | `/api/notes/tag-suggestions?term=&exclude=&exclude=&limit=` | – | `string[]` | `SuggestTagsAsync` (limit clamped 1..50) | – |
| GET | `/api/notes/{id:guid}` | – | `NoteWithAccess` | `GetWithAccessAsync` | 404 `note_not_found` |
| POST | `/api/notes` | `CreateNoteRequest` | 201 `Note` | `CreateAsync` | 400 `validation` (blank title) |
| PUT | `/api/notes/{id:guid}` | `AutosaveNoteRequest` | `Note` | `AutosaveAsync` (`UpdateAsync` = Metadata scope) | 400 `validation` (id mismatch), 403 `note_access_denied`, 404, 409 `save_conflict` |
| DELETE | `/api/notes/{id:guid}` | – | 204 | `TrashAsync` (own folder only; a no-op for others) | – |
| GET | `/api/trash` | – | `TrashedNoteSummary[]` | `ListTrashAsync` | – |
| POST | `/api/trash/{id:guid}/restore` | – | `Note` | `RestoreAsync` | 404 |
| DELETE | `/api/trash/{id:guid}` | – | 204 | `PurgeAsync` | – |
| POST | `/api/images` | raw bytes | 201 `ImageUploadResult` | `IImageUploadService.SaveAsync` (caller's own folder) | 413 `image_too_large`, 415 `unsupported_image` |
| POST | `/api/notes/{id:guid}/images` | raw bytes | 201 `ImageUploadResult` | `INoteService.SaveImageAsync` (owner's folder) | 403, 404, 413, 415 |
| GET | `/api/notes/{id:guid}/shares` | – | `NoteShareEntry[]` | `ListSharesAsync` | 403, 404 |
| GET | `/api/notes/{id:guid}/share-candidates?term=&limit=` | – | `ShareRecipientCandidate[]` | `SearchRecipientsAsync` | 403, 404 |
| PUT | `/api/notes/{id:guid}/shares/{userId:guid}` | `SetShareRequest` | 204 | `ShareAsync` (upsert) | 400 `invalid_operation`, 403, 404 |
| DELETE | `/api/notes/{id:guid}/shares/{userId:guid}` | – | 204 | `UnshareAsync` | 403, 404 |
| POST | `/api/notes/{id:guid}/leave` | – | 204 | `LeaveAsync` | – |

Every route also returns 401 when unauthenticated (no redirect), 400 `antiforgery` on a missing or invalid CSRF header (non-GET), and 500 `server_error` (generic detail, logged at Error) for anything unmapped.

**Unchanged, not under `/api`** (plain GETs or forms): `GET /images/{fileName}`, `GET /notes/{id}/images/{fileName}`, `GET /notes/{id}/pdf` (when enabled), `POST /logout`, `GET /login/oidc`, static-SSR `/login` and `/setup`. There are deliberately **no** endpoints for users, settings, reconcile or image cleanup. Those stay reachable only through `/settings`' circuit, which relies on render-tree-scoped event dispatch as today.

## Tests to add or update
- **JNotes.Tests (Core).**
  - New `Integration/AccountServiceTests.cs` (`CoreServicesFixture`, `ActAsUserA/B`, `CreateUserAsync`):
    - `GetMyAccountAsync` maps display name and initials;
    - a Member's update with the same email succeeds; a different email or `null` (when an email exists) throws `InvalidOperationException`;
    - an Admin changes their own email;
    - change password: wrong current → `IncorrectPasswordException`; 7 characters → `PasswordPolicyException`; an OIDC-only account (null hash) sets a password without a current one; success → `VerifyPasswordAsync` works with the new password.
  - `Users/UserManagementServiceTests.cs`: add "Member passing null email doesn't clear it" (throws).
  - New `Contracts/JsonContractTests.cs`: a round trip through `JNotesJsonContext` of `NoteSummary` (with `SharedWithMe`/`OutgoingShareCount` init props), `Note` (required members), `NoteWithAccess` (`IsOwner`/`CanEditBody` recomputed), and enums as strings.
  - `NoteSharingTests`: resolve `INoteImageReader`.
  - The rest stays valid apart from namespaces (`MarkdownRendererTests` and `PdfMarkdownRendererTests` now run against `JNotes.Markdown`).
- **New `tests/JNotes.ApiTests`** (xUnit 2.9.3, `Microsoft.AspNetCore.Mvc.Testing` 10.0.12, Test.Sdk, Npgsql; references Web and Client; links `../JNotes.Tests/Infrastructure/TestPostgresDatabase.cs` like UiTests; **runs by default**, needs PostgreSQL like the integration tests).
  - `Infrastructure/ApiAppFixture.cs`: a collection fixture with a `jnotes_api_<guid>` DB, temp notes and keys folders, and env vars set under a static lock exactly like `UiAppFixture` (including `ASPNETCORE_APPLICATIONNAME`, nulling `OLLAMA_URL`/`OIDC_*`, `AUTO_INDEX_INTERVAL_MINUTES=0`). It hosts on TestServer and creates `admin` (Admin), `alice` and `bob` (Members) through `IUserRepository`.
  - `ApiTestClient`: `CreateClient(new() { HandleCookies = true, AllowAutoRedirect = false })`. It signs in through the real `/login` form: GET it, post back every hidden `<input>`, and fill the inputs whose `id` is `username`/`password` (read their `name` from the HTML; don't hard-code). It then reads `/api/session` for the CSRF token.
  - `ApiAuthTests`:
    - anonymous `/api/notes` → 401 with no `Location`;
    - anonymous `/api/session` → `isAuthenticated:false`;
    - POST without the header → 400 `antiforgery`;
    - POST with another user's token → 400;
    - after `IUserManagementService.DeleteUserAsync(bob)`, bob's next call → 401;
    - after a role change (`IUserRepository` update or recreation; pick what the repository supports), the old cookie → 401.
  - `NotesApiTests`:
    - create, get, ContentOnly save, Metadata save; list ordering and `scope=SharedWithMe`; `limit=0` → 400; tag suggestions;
    - trash, restore, purge;
    - cross-user: bob GET/PUT on alice's id → 404; bob DELETE on alice's id → 204 and alice's file still live; id mismatch → 400.
  - `SharingApiTests` (the permission matrix over HTTP):
    - Read recipient PUT → 403;
    - Edit recipient PUT with a changed title → 200, title unchanged, body merged;
    - recipient GET shares → 403; stranger → 404;
    - share with self → 400; leave → 204 then 404 on GET.
  - `ImageApiTests`:
    - PNG bytes → 201, then `GET /images/{name}` → 200 `image/png`;
    - text bytes → 415; 10 MB + 1 byte → 413;
    - Edit recipient upload via `/api/notes/{id}/images` → the owner can GET it via `/images/{name}`;
    - Read recipient → 403.
  - `AccountApiTests`: Member null email → 400; Admin email change → 204; duplicate → 409; password wrong current, short, and OK (then the `/login` form works with the new password, on a throwaway user).
  - `ClientContractTests`: construct `HttpNoteService`, `HttpNoteSharingService`, `HttpAccountService` and `HttpImageUploadService` over the TestServer `HttpClient` with a recording `IUnauthorizedHandler`. Assert typed exceptions (`NoteNotFoundException`, `NoteAccessDeniedException`, `InvalidOperationException`, `DuplicateEmailException`), the 401 → handler invocation, and the antiforgery-retry path (clear the token, then the call still succeeds after the refresh).
  - `ArchitectureTests`: the referenced assemblies of `JNotes.Client`, `JNotes.Contracts` and `JNotes.Markdown` contain no `JNotes.Core`, `Microsoft.EntityFrameworkCore*`, `Npgsql*` or `YamlDotNet`.
  - `ApiErrorMapperTests` (unit): each mapped exception → status and code; an unknown exception → null.
- **UiTests** (opt-in).
  - Phase 2: the infrastructure changes above, plus new `RenderModeBoundaryTests`:
    - (a) admin `/` → account menu → Administration → URL `/settings`, h1 "Administration" visible; then click "All Notes" → `/` list visible;
    - (b) bob `GotoAsync("/settings")` → no "Administration" h1. Add `Allow` lines only for the exact expected 403/redirect responses if any appear.
  - Existing tests need no other changes. If a deliberate 404 from `/api` ever appears in a test, add a narrow `Allow(@"http 404: GET .*/api/notes/<id>")` plus the matching `console.error` line rather than broadening the defaults.
  - Phase 3: new `AccountTests`: create a throwaway user `carol<token>` through `app.Services`/`IUserRepository` and sign in through `/login` in the test. Update the first name and check the widget text; change the password (wrong, then right); sign in again with the new password in a fresh context.

## Manual verification (for the tester)
- Build/test: `dotnet build JNotes.slnx && dotnet format JNotes.slnx --verify-no-changes && dotnet test JNotes.slnx` and `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests`. The standing `jnotes-debug-db` must be running; never stop or recreate it.
- Run against throwaway data (never the real `jnotes` DB or `App_Data`):
  ```
  ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5231 \
  POSTGRES_HOST=localhost POSTGRES_PORT=5432 POSTGRES_DB=jnotes_wasm_scratch POSTGRES_USER=jnotes POSTGRES_PASSWORD=jnotes \
  NOTES_PATH=$TMPDIR/jnotes-wasm/notes DATA_PROTECTION_KEYS_PATH=$TMPDIR/jnotes-wasm/keys TZ=Australia/Melbourne \
  GOTENBERG_URL=http://localhost:3000 OLLAMA_URL= \
  dotnet run --project src/JNotes.Web --no-launch-profile
  ```
  EF `MigrateAsync` creates the database. If it doesn't, run `docker exec jnotes-debug-db createdb -U jnotes jnotes_wasm_scratch`. Open `http://localhost:5231`, create the first admin at `/setup`, then add a Member in Administration for the two-user checks.
- Release-size check: `dotnet publish src/JNotes.Web -c Release -o $TMPDIR/jnotes-pub`, run `dotnet $TMPDIR/jnotes-pub/JNotes.Web.dll` with the same env vars, and read the first-load size with the cache disabled.
- The per-phase click paths are in each phase's tester checklist. The manual-only items (not covered by UiTests) are clipboard paste, mermaid visuals, PDF content, dark-theme legibility, OIDC, the tab-close prompt, first-load size and typing latency on a large note (paste 2,000 lines and type; the preview must stay responsive).

## Docs to update (Phase 3)
- **CLAUDE.md**:
  - "What this is" (Blazor Web App: WASM UI + Server for Administration).
  - Commands (ApiTests; `dotnet test tests/JNotes.ApiTests`).
  - Architecture (six projects and the graph; Contracts and Markdown rules; Client never references Core; BannedSymbols in Client/Contracts/Markdown; the list of "Core interfaces Web consumes" moves to Contracts; `INoteImageReader`/`IImageUploadService` split; `IAccountService`).
  - "ICurrentUserContext gotcha" (now only for InteractiveServer trees: `/settings` and the dual-mode layout inside it; API endpoints and WASM pages are unaffected).
  - "Two revalidation mechanisms" (add per-request API validation and 401 → `/login`).
  - "Render-mode split" (rewrite: the `PageRenderModes` table, prerender off, `RouteAssemblies`, the cross-mode navigation rules D3/D4, the boot placeholder).
  - A new section "HTTP API (`/api`)" covering the endpoint list, CSRF header and retry, error codes, status pages disabled, `no-store`, JSON source generation.
  - "UI is MudBlazor" (`AddMudServices` in both Program.cs; `JNotesTheme` in Client).
  - Sidebar (components live in Client, are dual-mode, and the inject whitelist; search forceLoad).
  - Recent notes (HTTP in WASM).
  - Notes UI / NoteEditor (owner adopts only `UpdatedAt`; external-navigation confirm; visibilitychange flush; tab-close limitation).
  - Images ("Uploads ride the circuit" → raw-body `/api` uploads with CSRF; paste still uses a JS stream ref; MarkdownToolbar comment).
  - Mermaid and markdown rendering run in the browser via `JNotes.Markdown` (security notes unchanged); "Profile editing" and "Self-service password change" (`IAccountService`, rules in Core, Member email-null fix).
  - Tests (ApiTests; UiTests readiness via `.mud-layout`; expect timeout).
  - Docker gotcha (also verify `_framework/dotnet.js` and `.wasm`).
  - CSS (`MainLayout.razor.css` in Client; `boot.css`).
- **README.md**: the line-15 badge (Blazor Server) and the line-28 sentence.
- **docs/development.md**: the project-layout block (line 8) plus the new projects and test project.
- **docs/running-locally.md**: the first load downloads the WASM runtime; WASM debugging via the inspectUri profile.
- **docs/docker.md**: the compressed-asset verification.
- **docs/authentication.md**: a short note that sessions are the same cookie, the API is CSRF-protected, and role/deletion takes effect on the next request.
- **docs/README.md**: no change.
- `docs/configuration.md`: confirm there are no new env vars.

## Risks and edge cases
- **Cross-mode links** depend on the router's "intercepted + unknown → forceLoad" behaviour (verified in the .NET 10 source). A programmatic `NavigateTo` across modes without `forceLoad` shows NotFound. Grep `NavigateTo(` in Client and Web after Phase 2 and check each target.
- **Dual-mode components** must only inject services registered on both sides. A WASM-only service (e.g. `ClientSession`) injected into `MainLayout` breaks `/settings` with an activation error. ApiTests don't catch this; the UiTests Administration test and the tester's step 11 do.
- **Owner autosave adopting the response** would revert typing (fixed in Phase 2 step 4a; tester step 5).
- **Tab close** within the debounce: previously flushed by circuit teardown, now a browser prompt plus a visibilitychange flush. Mobile Safari may not prompt.
- **Playwright and `beforeunload`**: dialogs are auto-dismissed, which could stall a `GotoAsync` if a test navigates with unsaved edits. Current tests wait for "All changes saved" first. Keep that rule in new tests.
- **Development-only WASM assets** (hot-reload/debug-proxy scripts) might 404 under `dotnet test`. If UiTests report such a 404, disable the feature through its MSBuild property in `JNotes.Client.csproj` (property name UNVERIFIED; check the .NET 10 docs) rather than allow-listing it.
- **Trimming** (Release publish) can strip reflection-based members. Mitigated by JSON source generation. Check `dotnet publish` warnings for MudBlazor and Markdig, and run the Docker smoke test.
- **Markdig in interpreted WASM** runs on every keystroke; large notes may lag (tester check). If so, debounce `MarkdownPreview` re-render by about 150 ms. Don't move rendering server-side.
- **CSRF token staleness** (key rotation, identity change): handled by refresh plus one retry. Raw uploads are buffered so they can be retried.
- **Status code pages and `UseExceptionHandler`** must never turn `/api` errors into HTML: the feature is disabled for `/api` and the exception filter catches everything.
- **Exposure**: the API exposes only what the migrated pages already did, and every call goes through Core's access checks. The share-candidate search becomes scriptable (same data, Core clamps the limit at 20, no emails). The password-change endpoint is a current-password oracle with no rate limit, the same as `/login` today.
- **The Member-email-null gap** is fixed in Core (Phase 1), so Settings is covered too.
- `<AntiforgeryToken />` in `AccountMenu` may render empty in WASM without prerender. `/logout` never validated it, so sign-out is unaffected (pre-existing). Pre-existing as well: `Login.razor`'s `ReturnUrl` is not checked to be local (not in scope; flag it to the user).
- **Culture**: WASM formats `ToString("g")` with the browser culture instead of the server's (see Open questions).
- **Rollback**: Phase 1 is additive; revert its commits to restore the original tree. Phase 2: revert its commits and the app returns to Blazor Server (Phase 1's API stays harmlessly). Phase 3: revert and Account/ChangePassword return to Server mode (restore `/account` in `PageRenderModes`). Commit each phase separately, with the docs in Phase 3's commit.

## Resolved questions (answered by the user)
1. **Date/time culture:** accept the browser locale in migrated pages. Note the change in CLAUDE.md.
2. **Prerender:** off (D1). A brief "Loading JNotes…" on full page loads and a first-load runtime download are accepted.
3. **Rate limiting** on `POST /api/account/password` and `/login`: not in this change (parity with today). Track separately.
4. **Pre-existing bugs** (`Login` `ReturnUrl` not checked to be local; `POST /logout` without antiforgery validation): separate follow-up. Report them at the end; do not fix them here.

Also decided: do not commit unless the user asks. Each phase is left as uncommitted working-tree changes on `feature/wasm-ui` and verified before the next starts.

## Out of scope
- Offline, PWA or service worker; mobile or native clients; public API versioning, OpenAPI or tokens; CORS; AOT or `wasm-tools` native relinking.
- Moving Administration (`Settings.razor`), `/login` or `/setup` off their current modes, and adding any admin, user-management, settings, reconcile or image-cleanup HTTP endpoint.
- Changing autosave semantics beyond D15 (cross-tab locking stays last-writer-wins), the note file format, the index, migrations, auto-tagging, PDF export behaviour, or the theme.
- The standing debug containers (`jnotes-debug-*`): never stop, recreate or `down` them. Never touch the user's `jnotes` database or `App_Data`.
- Fixing the pre-existing `ReturnUrl` open-redirect and `/logout` CSRF (report them to the user only).

Key file paths:
- Existing: `/Users/joel/Code/Github/JNotes/src/JNotes.Web/Program.cs`, `/Users/joel/Code/Github/JNotes/src/JNotes.Web/Components/App.razor`, `/Users/joel/Code/Github/JNotes/src/JNotes.Web/Components/Routes.razor`, `/Users/joel/Code/Github/JNotes/src/JNotes.Web/Components/Layout/MainLayout.razor`, `/Users/joel/Code/Github/JNotes/src/JNotes.Web/Components/Pages/NoteEditor.razor`, `/Users/joel/Code/Github/JNotes/src/JNotes.Web/Components/Notes/TextNoteEditor.razor`, `/Users/joel/Code/Github/JNotes/src/JNotes.Core/Notes/INoteService.cs`, `/Users/joel/Code/Github/JNotes/src/JNotes.Core/Users/UserManagementService.cs`, `/Users/joel/Code/Github/JNotes/src/JNotes.Core/ServiceCollectionExtensions.cs`, `/Users/joel/Code/Github/JNotes/src/JNotes.Core/Serialization/MarkdownRenderer.cs`, `/Users/joel/Code/Github/JNotes/tests/JNotes.UiTests/Infrastructure/UiSession.cs`, `/Users/joel/Code/Github/JNotes/tests/JNotes.UiTests/Infrastructure/UiAppFixture.cs`, `/Users/joel/Code/Github/JNotes/Dockerfile`, `/Users/joel/Code/Github/JNotes/JNotes.slnx`
- New: `/Users/joel/Code/Github/JNotes/src/JNotes.Contracts/`, `/Users/joel/Code/Github/JNotes/src/JNotes.Markdown/`, `/Users/joel/Code/Github/JNotes/src/JNotes.Client/`, `/Users/joel/Code/Github/JNotes/src/JNotes.Web/Api/`, `/Users/joel/Code/Github/JNotes/tests/JNotes.ApiTests/`
