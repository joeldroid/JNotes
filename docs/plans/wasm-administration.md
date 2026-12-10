# Plan: Move Administration to WebAssembly and remove Blazor Server entirely

## Goal
Today, moving between a note (WebAssembly) and Administration (`/settings`, the only Blazor Server circuit) reloads the whole document and flashes the screen. This change rebuilds Administration as a WebAssembly page over new admin-only `/api/admin/*` endpoints and removes the Interactive Server render mode, so in-app navigation never does a full load. `/login`, `/setup` and `/Error` stay static SSR because they write cookies.

The profile-save force-reloads (My account, and an admin editing their own row) become in-app refreshes of the account widget. Sign-out, the session-lost redirect to `/login`, and the OIDC flows stay full loads.

Security is the main risk. Until now, user create, delete and reset relied on Blazor Server only dispatching events for buttons it had rendered. From now on, every admin operation is checked on the server twice:
- **Endpoint policy:** `AdminOnly`, against a cookie that `CookiePrincipalValidator` re-checks against the live `Users` row on every request.
- **Core:** a new `AdministrationService` that reads the caller's live row on every call.

Rules that today live only in the markup move into Core.

## Decisions (one line each, to show the user)
1. **One new page-facing interface, `IAdministrationService`** (Contracts). Core implements it as `AdministrationService`; the browser implements it as `HttpAdministrationService`. This follows the `IAccountService` pattern, so the Client never references Core.
2. **The admin check happens twice.** The endpoint group requires the existing `AdminOnly` policy (role claim, re-validated against the live row each request). Every `AdministrationService` method also reads the caller's live `Users` row and throws `AdminRequiredException` (403 `admin_required`) unless they are an Admin.
3. **`ISettingsService` stays role-agnostic.** Background services, `App.razor` and `/login` use it with no current user, so the role checks go in `AdministrationService`, not in `SettingsService`.
4. **`IUserManagementService.DeleteUserAsync` and `ResetPasswordAsync` now require a live Admin requester** (`AdminRequiredException`). Until now, delete had only the self and last-admin rules, and reset threw a plain `InvalidOperationException`.
5. **Rules that lived only in the markup move to Core.**
   - A non-blank username after trimming.
   - "A password or an email (or both)" when creating a user.
   - Email format on a profile edit that changes the email (an unchanged legacy value never blocks a save).
6. **New rule: an admin-created password must be at least `PasswordRules.MinLength` characters.** This matches reset and change; until now nothing checked it.
7. **Deletes are serialized in-process** (a static `SemaphoreSlim` in `UserManagementService`). Without it, two admins deleting each other at the same time could leave no admin. The app is single-instance, like the password limiter.
8. **Roles travel as `bool IsAdmin` in the DTOs.** `UserRole` stays in `Core.Data`; moving the EF entity's enum is avoided.
9. **Four Core exceptions move to `JNotes.Contracts.Users`** so the browser can re-throw them: `DuplicateUsernameException`, `InvalidUsernameException`, `CannotDeleteSelfException`, `CannotDeleteLastAdminException`. `ImageCleanupSchedule` (pure) moves to `JNotes.Contracts.Images` so the page can show its numbers. Global `<Using>`s already cover both namespaces everywhere.
10. **The notes folder path and the OIDC authority are sent only in `GET /api/admin/overview`**, which is admin-only. `/api/session` is unchanged.
11. **A failed image cleanup answers a fixed message.** It is 500 `image_cleanup_failed`, "Couldn't clean up images. See the server log.", logged at Warning with the exception type only. Until now the page showed `ex.Message`, which can contain paths.
12. **Admin actions write an Information audit line with ids only** (admin id, target id). They never log a username, email or password.
13. **The account widget refreshes in place** through a cascading `AccountRefresher` (same pattern as `NoteTreeRefresher`), replacing the `forceLoad` after a profile save.
14. **Blazor Server is removed completely.** That means `AddInteractiveServerComponents`, `AddInteractiveServerRenderMode`, `PageRenderModes.Server`, `ReconnectModal.*`, `JNotesRevalidatingAuthenticationStateProvider`, the `/_blazor` setup-gate exception, the cross-mode `forceLoad` rules and `PageTabRoute.IsServerPage`. Revalidation is now "the cookie validator on every `/api` request, plus the client's 401 redirect", which CLAUDE.md already calls stronger than the timer.
15. **On Administration, a new note tab can now close older tabs to make room**, like on any other WebAssembly list page. The "the circuit closes nothing for room" exception is gone.
16. **No re-authentication prompt for admin actions** (unchanged exposure: a stolen admin cookie already drove the circuit). This is listed under Open questions.

## Context found
- **Project rules (CLAUDE.md).** Client never references Core (pinned by `tests/JNotes.ApiTests/ArchitectureTests.cs`). New DTOs need `[JsonSerializable]` in `src/JNotes.Contracts/Api/JNotesJsonContext.cs`. Errors go through `src/JNotes.Web/Api/ApiErrorMapper.cs`, and only JNotes-owned exceptions with user-facing messages may be mapped. `InvalidOperationException` is caught locally per endpoint (`ApiResults.InvalidOperation`). Antiforgery is applied by the `/api` group (`ApiAntiforgeryFilter`). Web may not touch `File`/`Directory`/`DbContext` (`src/JNotes.Web/BannedSymbols.txt`). Migrations: none needed (no model change). Don't touch the debug containers or the `jnotes` database. Run `dotnet format`.
- **Today's Administration:** `src/JNotes.Web/Components/Pages/Settings.razor`. It injects `ISettingsService`, `INoteIndexReconciler`, `INoteService`, `IImageCleanupService`, `IAppTimeZoneProvider`, `IUserRepository`, `IUserManagementService`, `ICurrentUserContext`, `IOptions<OidcOptions>`, `IOptions<JNotesOptions>`, `NavigationManager` and `AuthenticationStateProvider`. Its `NavigateTo("/settings", forceLoad: true)` is at line 572.
- **Render modes:**
  - `src/JNotes.Web/Components/PageRenderModes.cs` (`/settings` → `Server`).
  - `src/JNotes.Web/Components/App.razor` (`<ReconnectModal />` when Server; `boot-failure.js` when WebAssembly).
  - `src/JNotes.Web/Program.cs`:
    - line 70 registers `JNotesRevalidatingAuthenticationStateProvider`;
    - line 66 is the existing `"AdminOnly"` policy;
    - line 175 is `RouteAssemblies(typeof(Program).Assembly, [])`;
    - lines 177–179 and 268–271 are `AddInteractiveServerComponents` / `AddInteractiveServerRenderMode`;
    - line 241 is the `/_blazor` setup-gate exception.
  - `src/JNotes.Web/Components/Layout/ReconnectModal.razor` (+ `.razor.css`, `.razor.js`).
  - `src/JNotes.Web/Auth/JNotesRevalidatingAuthenticationStateProvider.cs`.
- **Cross-mode code:**
  - `src/JNotes.Client/Layout/MainLayout.razor` line 425 (`RendererInfo.Name == "WebAssembly" ? capacity : null`) and line 454 (`forceLoad: … || PageTabRoute.IsServerPage(target)`).
  - `src/JNotes.Client/Layout/NavMenu.razor` lines 176–180 (search `forceLoad`).
  - `src/JNotes.Client/Layout/PageTabRoute.cs` line 60 (`IsServerPage`), tested in `tests/JNotes.ApiTests/PageTabRouteTests.cs` lines 91–98.
  - `src/JNotes.Client/Program.cs` line 11 comment, `src/JNotes.Client/Routing/RouteAssemblies.cs`, `src/JNotes.Client/Routes.razor`.
- **Force reloads to replace:** `src/JNotes.Client/Pages/Account.razor` line 161 (`NavigateTo("/account", forceLoad: true)`) and `Settings.razor` line 572.
- **Full loads that stay:**
  - `src/JNotes.Client/Api/NavigationUnauthorizedHandler.cs` and `src/JNotes.Client/Auth/RedirectToLogin.razor` (session lost);
  - `src/JNotes.Web/Components/Pages/Login.razor` line 118 and `Setup.razor` line 121 (static SSR);
  - the `/logout` form and `/login/oidc`.
- **Core:**
  - `src/JNotes.Core/Users/UserManagementService.cs`: delete checks self and last admin but not the requester's role; reset checks the requester's role (`InvalidOperationException`) and refuses your own account; update checks admin-or-self and Admin-only email. Its interface is `src/JNotes.Core/Users/IUserManagementService.cs`.
  - `src/JNotes.Core/Users/EfUserRepository.cs`: `CreateUserAsync` checks lowercase, email format and duplicates, with no role check; `/setup` uses it. `UpdateProfileAsync` doesn't validate the email format.
  - `src/JNotes.Core/Settings/SettingsService.cs`: the lockout rule is in `SetPasswordAuthEnabledAsync`; the interval range is in `SetImageCleanupIntervalDaysAsync` (`ArgumentOutOfRangeException`).
  - `src/JNotes.Core/Indexing/INoteIndexReconciler.cs`, `ReconciliationResult.cs`.
  - `src/JNotes.Core/Images/IImageCleanupService.cs`, `ImageCleanupResult.cs` (`AllUsersImageCleanupResult`), `ImageCleanupSchedule.cs`.
  - `src/JNotes.Core/Users/OidcOptions.cs`.
  - `src/JNotes.Core/ServiceCollectionExtensions.cs` (`AddJNotesCore`, lines 124–165).
- **Patterns to mirror:**
  - Core service with implicit current user: `src/JNotes.Core/Users/AccountService.cs`.
  - Endpoints: `src/JNotes.Web/Api/AccountEndpoints.cs`, `ApiEndpoints.cs`, `ApiResults.cs`, `ApiExceptionFilter.cs`.
  - Client:
    - `src/JNotes.Client/Api/HttpAccountService.cs`;
    - `HttpApiTokenService.cs` (maps `validation` back to a typed exception);
    - `JNotesApiClient.cs` (`ToException`, lines 155–174);
    - `src/JNotes.Client/ClientServiceCollectionExtensions.cs`.
  - Cascading refresher: `src/JNotes.Client/Layout/NoteTreeRefresher.cs`.
  - Form page: `src/JNotes.Client/Pages/ChangePassword.razor` (`EditForm` + `DataAnnotationsValidator` already used in WebAssembly).
- **Contracts:** `src/JNotes.Contracts/Api/ApiDtos.cs`, `ApiRoutes.cs`, `ApiErrorCodes.cs`, `JNotesJsonContext.cs`; `src/JNotes.Contracts/Users/*` (namespace `JNotes.Contracts.Users`, global-using'd in Core, Web, Client and every test project; Client `_Imports.razor` imports it too).
- **Tests:**
  - `tests/JNotes.ApiTests/ApiAuthTests.cs` lines 194–286: route enumeration. `No_api_route_exposes_admin_users_settings_reconcile_rescan_or_cleanup` must be replaced. `Every_non_GET_api_endpoint_requires_the_antiforgery_header` uses Alice, a Member, who will now get 403 on admin routes.
  - Fixtures: `tests/JNotes.ApiTests/Infrastructure/ApiAppFixture.cs` (`Admin`/`Alice`/`Bob`, `CreateThrowawayUserAsync(role)`, `Logs` is the `RecordingLoggerProvider`), `ApiTestClient`, `ClientContractTests.cs` (how the `Http*` services are built over the TestServer client).
  - Core: `tests/JNotes.Tests/Users/UserManagementServiceTests.cs` (lines 89–90 and 175–176 expect the old exceptions); `tests/JNotes.Tests/Integration/ApiTokenServiceTests.cs` line 324; `tests/JNotes.Tests/Integration/NoteSharingTests.cs` lines 529 and 546 (Member `UserAId` deletes users; must become an admin); `tests/JNotes.Tests/Integration/CoreServicesFixture.cs` (`CreateUserAsync(name, role)`, `ActAs`).
  - UI: `RenderModeBoundaryTests.cs`, `AccountTests.cs` (lines 21–110), `ShellTests.cs` (lines 73–89, 116–158, 201–220), `SidebarTests.cs` (204), `ThemeTests.cs` (104), `WorkspaceTests.cs` (317, 341–374, 405), `NoteTabsTests.cs` (505–539), `PageTabTests.cs` (128–171), `Infrastructure/UiSession.cs` (122–128 comment), `Infrastructure/Ui.cs`.

### Every operation `Settings.razor` performs today, and where each check will live

| UI action | Core method today | Check today | Check after this change |
|---|---|---|---|
| Load page (notes folder, count, interval, last run, OIDC, password-auth flag, users) | `ISettingsService.Get*`, `INoteService.ListAsync`, `IUserRepository.GetAllUsersAsync`, options | route `[Authorize(Roles=Admin)]` + `AuthorizeView` + `IsInRole` (claims) | `GET /api/admin/overview` and `GET /api/admin/users`: `AdminOnly` policy + `AdministrationService.RequireAdminAsync` (live row) |
| Toggle password login | `ISettingsService.SetPasswordAuthEnabledAsync` | markup only (+ Core lockout rule) | policy + `RequireAdminAsync`; lockout rule unchanged in `SettingsService` |
| Rescan now (own notes) | `INoteIndexReconciler.RescanAsync(me)` | markup only | policy + `RequireAdminAsync` |
| Save image-cleanup interval | `ISettingsService.SetImageCleanupIntervalDaysAsync` | markup only (+ Core range check) | policy + `RequireAdminAsync` + range check (`AdminValidationException`) |
| Clean up now (all users) | `IImageCleanupService.CleanUpAllUsersAsync` | markup only | policy + `RequireAdminAsync` |
| Add user | `IUserRepository.CreateUserAsync` | markup only (+ lowercase, email format and duplicates in the repository; "password or email" and "username required" in markup only) | policy + `RequireAdminAsync` + non-blank, password-or-email and min-length in `AdministrationService`; the repository checks stay |
| Edit profile (any user) | `IUserManagementService.UpdateProfileAsync(target, me, …)` | Core: admin-or-self, Admin-only email (live row) | policy + `RequireAdminAsync` + target exists (404) + existing Core checks + new email-format check on change |
| Reset password | `IUserManagementService.ResetPasswordAsync(target, me, pw)` | Core: admin (live row), not self, min length | policy + `RequireAdminAsync` + target exists (404) + Core (now `AdminRequiredException`) |
| Delete user | `IUserManagementService.DeleteUserAsync(target, me)` | Core: not self, not the last admin; **no role check**; the folder is archived before the row is deleted | policy + `RequireAdminAsync` + Core: **requester must be Admin (new)**, not self, not the last admin, serialized; archive before delete unchanged |
| "(you)" label, Reset disabled on own row, Delete disabled on self or last admin | none | markup | markup kept as UX; all three rules are enforced in Core |

## Steps

### Phase 1: Contracts and Core (the solution builds; the old `Settings.razor` still works)

1. **Move these exceptions to Contracts** (`git mv` each file, then change the namespace to `JNotes.Contracts.Users`):
   - `src/JNotes.Core/Users/DuplicateUsernameException.cs` → `src/JNotes.Contracts/Users/`. Change its constructor to `(string username, Exception? innerException = null)`. Its callers in `EfUserRepository` still pass an inner exception.
   - `src/JNotes.Core/Users/InvalidUsernameException.cs` → `src/JNotes.Contracts/Users/`.
   - `src/JNotes.Core/Users/CannotDeleteSelfException.cs` → `src/JNotes.Contracts/Users/`.
   - `src/JNotes.Core/Users/CannotDeleteLastAdminException.cs` → `src/JNotes.Contracts/Users/`.
   - In each moved file's doc comment, replace any `<see cref="IUserRepository…"/>` / `<see cref="IUserManagementService…"/>` with `<c>…</c>`: Contracts can't see Core.
2. **Move `src/JNotes.Core/Images/ImageCleanupSchedule.cs`** to `src/JNotes.Contracts/Images/ImageCleanupSchedule.cs` (namespace `JNotes.Contracts.Images`, contents unchanged). Fix the crefs that pointed at it:
   - `src/JNotes.Core/Settings/ISettingsService.cs` lines 30 and 34 → `<see cref="ImageCleanupSchedule.DefaultIntervalDays"/>` (resolves through the global using);
   - `src/JNotes.Core/Images/IImageCleanupService.cs` line 18;
   - `src/JNotes.Core/Images/ImageCleanupResult.cs` line 6.
3. **New exceptions in `src/JNotes.Contracts/Users/`.** Each is sealed and has a fixed, user-facing message:
   - `AdminRequiredException.cs`: `public sealed class AdminRequiredException() : Exception("Only an admin can do that.")`, plus a `(string message)` constructor for the client.
   - `UserNotFoundException.cs`: "That user doesn't exist any more."
   - `AdminValidationException.cs`: `(string message) : Exception(message)`. Every message is a fixed sentence and never echoes the input.
   - `ImageCleanupFailedException.cs`: "Couldn't clean up images. See the server log."
4. **New `src/JNotes.Contracts/Users/AdminModels.cs`** (namespace `JNotes.Contracts.Users`), all `public sealed record`:
   - `AdminOverview(bool PasswordAuthEnabled, bool OidcConfigured, string? OidcAuthority, string NotesFolderPath, int IndexedNoteCount, int AutoIndexIntervalMinutes, int ImageCleanupIntervalDays, DateTimeOffset? ImageCleanupLastRunUtc)`.
   - `AdminUser(Guid Id, string Username, string? FirstName, string? LastName, string? Email, bool IsAdmin, bool HasPassword, bool HasOidc, DateTimeOffset CreatedAt)`. Never carries the hash, the security stamp or the OIDC subject value.
   - `AdminRescanResult(int Added, int Updated, int Removed, IReadOnlyList<string> Errors, int IndexedNoteCount)`.
   - `AdminImageCleanupResult(int UsersCleaned, int UsersFailed, int Deleted, long BytesFreed, int SkippedRecent, DateTimeOffset? LastRunUtc)`.
5. **New `src/JNotes.Contracts/Users/IAdministrationService.cs`.** Doc comment: "Administration for Admins only. Every method re-checks the caller's live account and throws `AdminRequiredException` otherwise; implicit current user, like `IAccountService`." Members, each taking a trailing `CancellationToken cancellationToken = default`:
   ```csharp
   Task<AdminOverview> GetOverviewAsync(CancellationToken cancellationToken = default);
   Task SetPasswordAuthEnabledAsync(bool enabled, …);
   Task<AdminRescanResult> RescanMyNotesAsync(…);
   Task SetImageCleanupIntervalDaysAsync(int days, …);
   Task<AdminImageCleanupResult> CleanUpImagesNowAsync(…);
   Task<IReadOnlyList<AdminUser>> ListUsersAsync(…);
   Task<AdminUser> CreateUserAsync(string username, bool isAdmin, string? email, string? password, …);
   Task UpdateUserProfileAsync(Guid userId, string? firstName, string? lastName, string? email, …);
   Task ResetUserPasswordAsync(Guid userId, string newPassword, …);
   Task DeleteUserAsync(Guid userId, …);
   ```
   Document the exceptions per method, as the table in "Endpoint table" below lists them.
6. **`src/JNotes.Core/Users/UserManagementService.cs`.**
   - Add `private static readonly SemaphoreSlim DeleteGate = new(1, 1);`.
   - `DeleteUserAsync`:
     1. Keep the self check first (`CannotDeleteSelfException`).
     2. Load the requester. Throw `AdminRequiredException` unless its `Role == UserRole.Admin`.
     3. Take `DeleteGate` (`await WaitAsync(ct)`, `try/finally Release`) around the existing body: target lookup, the last-admin count, archive, then row delete. The order is unchanged (archive first).
   - `ResetPasswordAsync`: replace `throw new InvalidOperationException("Only an admin can reset a password.")` with `throw new AdminRequiredException()`. Keep the self check (`InvalidOperationException("Change your own password from My Account.")`) and the length check.
   - `UpdateProfileAsync`: after the existing email-permission check, if `email is not null && !string.Equals(email, target.Email, StringComparison.Ordinal) && !UserValidation.IsValidEmail(email)`, throw `new InvalidEmailException(email)`.
   - Update `IUserManagementService` doc comments: `AdminRequiredException` for delete and reset; `InvalidEmailException` for update.
7. **New `src/JNotes.Core/Administration/AdministrationService.cs`** (namespace `JNotes.Core.Administration`, `public sealed class AdministrationService : IAdministrationService`).
   - **Constructor:** `ICurrentUserContext currentUser, IUserRepository users, IUserManagementService userManagement, ISettingsService settings, INoteIndexReconciler reconciler, IImageCleanupService imageCleanup, INoteService notes, IOptions<OidcOptions> oidc, IOptions<JNotesOptions> options, ILogger<AdministrationService> logger`.
   - **`private async Task<UserAccount> RequireAdminAsync(CancellationToken ct)`:** `var me = await users.GetUserByIdAsync(currentUser.UserId, ct); if (me?.Role != UserRole.Admin) throw new AdminRequiredException(); return me;`. **Every public method calls this first**, before reading or validating anything.
   - **`GetOverviewAsync`:**
     - `PasswordAuthEnabled` = `settings.GetPasswordAuthEnabledAsync`.
     - `OidcConfigured` = `oidc.Value.IsConfigured`.
     - `OidcAuthority` = configured ? `oidc.Value.Authority` : null. Never `ClientId` or `ClientSecret`.
     - `NotesFolderPath` = `settings.GetNotesFolderPathAsync`.
     - `IndexedNoteCount` = `(await notes.ListAsync(new NoteSearchQuery(), ct)).Count`, the same as today.
     - `AutoIndexIntervalMinutes` = `options.Value.AutoIndexIntervalMinutes`.
     - The two image-cleanup settings.
   - **`SetPasswordAuthEnabledAsync`:** calls `settings.SetPasswordAuthEnabledAsync`. The lockout `InvalidOperationException` propagates; the endpoint maps it to 400. Logs `"Admin {AdminId} set password login to {Enabled}."`.
   - **`RescanMyNotesAsync`:** `reconciler.RescanAsync(me.Id)`, then the count as above. Maps to `AdminRescanResult`.
   - **`SetImageCleanupIntervalDaysAsync`:** if `!ImageCleanupSchedule.IsValidIntervalDays(days)`, throw `new AdminValidationException($"Enter a whole number of days from {ImageCleanupSchedule.DisabledIntervalDays} to {ImageCleanupSchedule.MaxIntervalDays}.")`. Otherwise call settings, then log.
   - **`CleanUpImagesNowAsync`:**
     - Call `imageCleanup.CleanUpAllUsersAsync(ImageCleanupSchedule.MinImageAge, ct)`, then `GetImageCleanupLastRunUtcAsync`, and map the result.
     - Catch `IOException or UnauthorizedAccessException`: `logger.LogWarning("Manual image cleanup failed ({ExceptionType}).", ex.GetType().Name)` (not the exception object, whose message may hold paths), then `throw new ImageCleanupFailedException()`.
   - **`ListUsersAsync`:** `users.GetAllUsersAsync` mapped to `AdminUser`:
     - `IsAdmin = Role == Admin`;
     - `HasPassword = PasswordHash is not null`;
     - `HasOidc = OidcSubject is not null`.
   - **`CreateUserAsync`:**
     1. `username = (username ?? "").Trim()`. If empty, throw `AdminValidationException("Enter a username.")`.
     2. `email = string.IsNullOrWhiteSpace(email) ? null : email.Trim()`.
     3. `password = string.IsNullOrWhiteSpace(password) ? null : password` (the old UI's semantics).
     4. If both are null, throw `AdminValidationException("Set a password, an email (for OIDC), or both.")`.
     5. If `password is not null && password.Length < PasswordRules.MinLength`, throw `PasswordPolicyException($"Password must be at least {PasswordRules.MinLength} characters.")`.
     6. Call `users.CreateUserAsync(username, isAdmin ? UserRole.Admin : UserRole.Member, email, password, ct)`. Let `InvalidUsernameException`, `InvalidEmailException`, `DuplicateUsernameException` and `DuplicateEmailException` propagate.
     7. Log `"Admin {AdminId} created user {UserId}."` and return the mapped `AdminUser`.
   - **`UpdateUserProfileAsync`:** trim and null-blank all three fields. If `users.GetUserByIdAsync(userId)` is null, throw `UserNotFoundException`. Then call `userManagement.UpdateProfileAsync(userId, me.Id, …)` and log.
   - **`ResetUserPasswordAsync`:** if the target is missing, throw `UserNotFoundException`. Then call `userManagement.ResetPasswordAsync(userId, me.Id, newPassword ?? "", ct)` and log `"Admin {AdminId} reset the password of user {UserId}."`.
   - **`DeleteUserAsync`:** call `userManagement.DeleteUserAsync(userId, me.Id, ct)`. A missing target is still a no-op, so a retry stays idempotent. Log.
   - **Never log** usernames, emails, names, passwords or paths.
8. **`src/JNotes.Core/ServiceCollectionExtensions.cs`:** after the `IAccountService` line, add `services.AddScoped<IAdministrationService, AdministrationService>();` with the comment "Administration over /api/admin (implicit current user; re-checks the live Admin role on every call)". Add `using JNotes.Core.Administration;`.
9. Build. The old `src/JNotes.Web/Components/Pages/Settings.razor` still compiles: the moved types resolve through the global usings.

### Phase 2: the `/api/admin` endpoints (the solution builds; ApiTests pass)

10. **`src/JNotes.Contracts/Api/ApiDtos.cs`:** add
    - `SetPasswordAuthRequest(bool Enabled)`;
    - `SetImageCleanupIntervalRequest(int Days)`;
    - `CreateUserRequest(string Username, bool IsAdmin, string? Email, string? Password)`;
    - `ResetPasswordRequest(string NewPassword)`.
    The profile edit reuses `UpdateProfileRequest`.
11. **`src/JNotes.Contracts/Api/JNotesJsonContext.cs`:** add `[JsonSerializable]` for
    - the four request DTOs above;
    - `AdminOverview`, `AdminUser`, `IReadOnlyList<AdminUser>`, `List<AdminUser>`;
    - `AdminRescanResult`, `AdminImageCleanupResult`.
12. **`src/JNotes.Contracts/Api/ApiErrorCodes.cs`:** add
    - `AdminRequired = "admin_required"`;
    - `UserNotFound = "user_not_found"`;
    - `DuplicateUsername = "duplicate_username"`;
    - `InvalidUsername = "invalid_username"`;
    - `CannotDeleteSelf = "cannot_delete_self"`;
    - `CannotDeleteLastAdmin = "cannot_delete_last_admin"`;
    - `ImageCleanupFailed = "image_cleanup_failed"`.
13. **`src/JNotes.Contracts/Api/ApiRoutes.cs`:** add
    - `AdminOverview = "api/admin/overview"`;
    - `AdminPasswordAuth = "api/admin/security/password-auth"`;
    - `AdminRescan = "api/admin/index/rescan"`;
    - `AdminImageCleanupInterval = "api/admin/images/cleanup-interval"`;
    - `AdminImageCleanup = "api/admin/images/cleanup"`;
    - `AdminUsers = "api/admin/users"`;
    - `AdminUser(Guid id) => $"api/admin/users/{id}"`;
    - `AdminUserProfile(Guid id) => $"api/admin/users/{id}/profile"`;
    - `AdminUserPassword(Guid id) => $"api/admin/users/{id}/password"`.
14. **`src/JNotes.Web/Api/ApiErrorMapper.cs`:** add these arms (all are JNotes-owned exceptions with user-facing messages):
    - `AdminRequiredException` → 403 `AdminRequired`;
    - `UserNotFoundException` → 404 `UserNotFound`;
    - `DuplicateUsernameException` → 409 `DuplicateUsername`;
    - `InvalidUsernameException` → 400 `InvalidUsername`;
    - `CannotDeleteSelfException` → 400 `CannotDeleteSelf`;
    - `CannotDeleteLastAdminException` → 409 `CannotDeleteLastAdmin`;
    - `AdminValidationException` → 400 `Validation`;
    - `ImageCleanupFailedException` → 500 `ImageCleanupFailed`.
15. **New `src/JNotes.Web/Auth/AuthPolicies.cs`:** `internal static class AuthPolicies { public const string AdminOnly = "AdminOnly"; }`. In `src/JNotes.Web/Program.cs` line 66, use `AuthPolicies.AdminOnly`.
16. **New `src/JNotes.Web/Api/AdminEndpoints.cs`**, an `internal static class AdminEndpoints` with `MapAdminEndpoints(this IEndpointRouteBuilder api)`:
    - `var admin = api.MapGroup("/admin").RequireAuthorization(AuthPolicies.AdminOnly);`. It nests inside the `/api` group, so it inherits `RequireAuthorization()`, `ApiExceptionFilter` and `ApiAntiforgeryFilter`.
    - Map the routes in the endpoint table below. Each handler injects `IAdministrationService admin` and `CancellationToken`.
    - Catch `InvalidOperationException` locally, as `ApiResults.InvalidOperation(ex)`, **only** in the password-auth, profile and reset-password handlers (the Core messages there are user-facing).
    - Never log a request DTO.
    - Doc comment: "Admin-only: the AdminOnly policy here, and AdministrationService re-checks the live role in Core."
17. **`src/JNotes.Web/Api/ApiEndpoints.cs`:** call `api.MapAdminEndpoints();`. Replace the summary's sentence "There are deliberately no admin … endpoints" with "Admin operations live only under /api/admin (AdminEndpoints), behind the AdminOnly policy, and Core re-checks the live role."

#### Endpoint table (all under the `/api` group: authenticated, `Cache-Control: no-store`, JSON problems; every non-GET needs `X-CSRF-TOKEN`, else 400 `antiforgery`)

Common answers: anonymous → **401** (no `Location`). A signed-in Member → **403** (empty body, from the cookie's `OnRedirectToAccessDenied`). An Admin whose role changed since sign-in → **401** (cookie validator). Core's own refusal → 403 `admin_required`.

| Method | Route | Request | Success | Errors |
|---|---|---|---|---|
| GET | `/api/admin/overview` | none | 200 `AdminOverview` | none beyond the common answers |
| PUT | `/api/admin/security/password-auth` | `SetPasswordAuthRequest` | 204 | 400 `invalid_operation` (lockout without OIDC) |
| POST | `/api/admin/index/rescan` | none | 200 `AdminRescanResult` | none beyond the common answers |
| PUT | `/api/admin/images/cleanup-interval` | `SetImageCleanupIntervalRequest` | 204 | 400 `validation` |
| POST | `/api/admin/images/cleanup` | none | 200 `AdminImageCleanupResult` | 500 `image_cleanup_failed` |
| GET | `/api/admin/users` | none | 200 `AdminUser[]` | none beyond the common answers |
| POST | `/api/admin/users` | `CreateUserRequest` | 200 `AdminUser` | 400 `validation`, `invalid_username`, `invalid_email`, `password_policy`; 409 `duplicate_username`, `duplicate_email` |
| PUT | `/api/admin/users/{id:guid}/profile` | `UpdateProfileRequest` | 204 | 404 `user_not_found`; 400 `invalid_email`, `invalid_operation`; 409 `duplicate_email` |
| POST | `/api/admin/users/{id:guid}/password` | `ResetPasswordRequest` | 204 | 404 `user_not_found`; 400 `password_policy`, `invalid_operation` (your own account) |
| DELETE | `/api/admin/users/{id:guid}` | none | 204 (also when already gone) | 400 `cannot_delete_self`; 409 `cannot_delete_last_admin` |

18. Update the ApiTests in Phase 2 (see "Tests to add or update": `ApiAuthTests`, `ApiErrorMapperTests`, the new `AdminApiTests`). Build and run ApiTests.

### Phase 3: Administration in WebAssembly, Blazor Server removed (one phase, because moving the page and removing the circuit must land together)

19. **`src/JNotes.Client/Api/JNotesApiClient.cs` `ToException`:** add
    - `AdminRequired` → `new AdminRequiredException(detail ?? "Only an admin can do that.")`;
    - `UserNotFound` → `new UserNotFoundException()`;
    - `CannotDeleteSelf` → `new CannotDeleteSelfException()`;
    - `CannotDeleteLastAdmin` → `new CannotDeleteLastAdminException()`;
    - `ImageCleanupFailed` → `new ImageCleanupFailedException()`.
    Do **not** map `validation` generically. That stays as it is.
20. **New `src/JNotes.Client/Api/HttpAdministrationService.cs`:** `public sealed class HttpAdministrationService(JNotesApiClient api) : IAdministrationService`. Each method calls its `ApiRoutes` entry with the `JNotesJsonContext.Default.*` type info, mirroring `HttpAccountService`.
    - `CreateUserAsync` passes `email:`. It catches `ApiException ex` with code `duplicate_username` → `throw new DuplicateUsernameException(username)`, `invalid_username` → `new InvalidUsernameException(username)`, `validation` → `new AdminValidationException(ex.Detail ?? "Check the form.")`.
    - `UpdateUserProfileAsync` passes `email:`.
    - `SetImageCleanupIntervalDaysAsync` maps `validation` → `AdminValidationException`.
    - Every other `ApiException` propagates.
21. **`src/JNotes.Client/ClientServiceCollectionExtensions.cs`:** `services.AddScoped<IAdministrationService, HttpAdministrationService>();`.
22. **New `src/JNotes.Client/Layout/AccountRefresher.cs`:** a copy of `NoteTreeRefresher`'s shape (`Func<Task>? Refresh`, `Task RequestAsync()`). Doc: "Lets a page ask MainLayout to reload the account widget (name and initials) after a profile change, without a page reload."
23. **`src/JNotes.Client/Layout/MainLayout.razor`.**
    - Add the field `private readonly AccountRefresher _accountRefresher = new();`. In `OnInitializedAsync` set `_accountRefresher.Refresh = () => InvokeAsync(RefreshAccountAsync);`.
    - Wrap `@Body` in one more `<CascadingValue Value="_accountRefresher" IsFixed="true">`.
    - Add `RefreshAccountAsync()`: `try { _me = await AccountService.GetMyAccountAsync(); } catch (ApiException ex) when (ex.IsUnauthorized) { } catch (Exception ex) { Logger.LogWarning(ex, "Could not reload the account for the sidebar."); }`, then `if (!_disposed) StateHasChanged();`. Clear it in `DisposeAsync`.
    - Line 425: pass `capacity` unconditionally, and remove the "/settings' circuit" comment.
    - Line 454: `Navigation.NavigateTo(target);`. Remove the render-mode comment.
    - Rewrite the comments at lines 14 ("router force-loads across render modes") and 185–188 ("Dual-mode …"): the layout runs only in WebAssembly.
    - Lines 489–490 and 520: replace the "circuit" wording with "session".
    - Keep the JS exception guards (harmless).
24. **`src/JNotes.Client/Layout/NavMenu.razor` lines 176–180:** `NavigationManager.NavigateTo(trimmed.Length == 0 ? "/" : $"/?q={Uri.EscapeDataString(trimmed)}");`. Delete the cross-mode comment. Update the line-139 comment (no circuit).
25. **`src/JNotes.Client/Layout/PageTabRoute.cs`:** delete `IsServerPage` (line 60) and its doc comment. `/settings` stays in the allowlist and the title and icon maps.
26. **`src/JNotes.Client/Pages/Account.razor`.**
    - Add `[CascadingParameter] private AccountRefresher? AccountRefresher { get; set; }` and `private bool _profileSaved;`.
    - In `SaveProfileAsync`, replace the `NavigateTo("/account", forceLoad: true)` block with:
      1. `_me = await AccountService.GetMyAccountAsync();` and re-fill the three fields from `_me`;
      2. `_profileSaved = true;`;
      3. `await (AccountRefresher?.RequestAsync() ?? Task.CompletedTask);`.
    - Set `_profileSaved = false` at the start of a save and in each catch.
    - Render `<Alert Severity="AlertSeverity.Success">Profile saved.</Alert>` when `_profileSaved`.
27. **New `src/JNotes.Client/Pages/Settings.razor`** (route `/settings`, `@attribute [Authorize(Roles = "Admin")]`). This is a port of the Web page with the same markup, ids, labels, button texts, dialog titles and `jn-*` classes; the UI tests select by those. Differences:
    - **Injects:** `IAdministrationService Admin`, `IAppTimeZoneProvider TimeZoneProvider`, `ClientSession Session`. Add `[CascadingParameter] AccountRefresher? AccountRefresher`. No `AuthenticationStateProvider`; the BL0013 suppression goes away.
    - **The `<h1 class="jn-page-title">Administration</h1>` renders immediately**, outside any loading branch (`WorkspaceTests.A_full_load_focuses_the_page_heading` relies on this). Keep the `<AuthorizeView Roles="Admin" Context="adminAuthContext">` wrapper, as display only.
    - **Loading:** `OnInitializedAsync` loads `GetOverviewAsync()` and `ListUsersAsync()`; show a `jn-page-message` "Loading…" until both arrive.
      - `ApiException { IsUnauthorized: true }`: return quietly.
      - `AdminRequiredException`, or `ApiException { Status: 403 }`: show "You are not authorized to view this page." and render no sections.
      - Anything else: show `<Alert Severity="Error">Couldn't load Administration.</Alert>` and log a warning through an injected `ILogger<Settings>`.
    - **Security section:** `_oidc` comes from `overview.OidcConfigured` / `OidcAuthority`. The toggle calls `Admin.SetPasswordAuthEnabledAsync`; on `InvalidOperationException ex` show `ex.Message` and bump `_securityVersion`.
    - **Storage section:** `overview.NotesFolderPath` and `IndexedNoteCount`.
    - **Index section:** the text uses `overview.AutoIndexIntervalMinutes`. Rescan calls `Admin.RescanMyNotesAsync()`, shows Added/Updated/Removed/Errors, and updates the count from the result. Use `try/finally` for `_isRescanning`.
    - **Images section:** the constants come from `ImageCleanupSchedule` (now in Contracts).
      - Save calls `Admin.SetImageCleanupIntervalDaysAsync`; on `AdminValidationException ex` show `ex.Message` as an error.
      - "Clean up now" calls `Admin.CleanUpImagesNowAsync()`; `LastRunUtc` updates the "Last cleanup" line; on `ImageCleanupFailedException ex` show `ex.Message`.
      - Last run shows `TimeZoneProvider.ToAppTimeZone(lastRun).ToString("f")`.
    - **User table:** iterates `IReadOnlyList<AdminUser>`.
      - `isSelf = user.Id == Session.Current.UserId`; `isLastAdmin = user.IsAdmin && _adminCount <= 1`.
      - Role column `@(user.IsAdmin ? "Admin" : "Member")`; auth methods from `HasPassword`/`HasOidc`; Created `user.CreatedAt.LocalDateTime.ToString("d")`.
    - **Add user:** `EditForm` with `DataAnnotationsValidator`. The model has `[Required] Username`, `string Role = "Member"` (an `InputSelect` with option values `Member`/`Admin`), `Email` and `Password`. Keep the up-front lowercase/email checks out (Core enforces them; the client has no `UserValidation`). Call `Admin.CreateUserAsync(_newUser.Username, _newUser.Role == "Admin", _newUser.Email, _newUser.Password)` and catch:
      - `DuplicateUsernameException`, `DuplicateEmailException`, `InvalidUsernameException`, `InvalidEmailException`, `AdminValidationException`, `PasswordPolicyException` → `_createUserError = ex.Message`;
      - unauthorized 401 → quiet;
      - `AdminRequiredException` → the not-authorized message.
      On success, reset the model and refresh the users.
    - **Edit profile dialog:** calls `Admin.UpdateUserProfileAsync`.
      - Catch `DuplicateEmailException`, `InvalidEmailException`, `InvalidOperationException`, `UserNotFoundException` → `_editProfileError = ex.Message`.
      - On success, close, `await RefreshUsersAsync()`, and when `targetId == Session.Current.UserId`, `await (AccountRefresher?.RequestAsync() ?? Task.CompletedTask)`. **No `forceLoad`.**
    - **Reset password dialog:** keep the up-front `PasswordRules.MinLength` check. Call `Admin.ResetUserPasswordAsync`; catch `InvalidOperationException`, `PasswordPolicyException`, `UserNotFoundException` → `ex.Message`.
    - **Delete dialog:** call `Admin.DeleteUserAsync`; catch `CannotDeleteSelfException`, `CannotDeleteLastAdminException` → `ex.Message`. On success, refresh the users.
    - Every mutation also catches `ApiException ex when ex.IsUnauthorized` quietly.
    - Replace the "circuit / handler id" comments with: "Display only: every action is authorized by /api/admin and re-checked in Core."
28. **Delete** `src/JNotes.Web/Components/Pages/Settings.razor`.
29. **Delete** `src/JNotes.Web/Components/Layout/ReconnectModal.razor`, `ReconnectModal.razor.css` and `ReconnectModal.razor.js`.
30. **Delete** `src/JNotes.Web/Auth/JNotesRevalidatingAuthenticationStateProvider.cs`.
31. **`src/JNotes.Web/Components/PageRenderModes.cs`:** remove `Server` and the `/settings` branch. `ForPath` returns `null` for `/login`, `/setup` and `/Error`, and `WebAssembly` otherwise. Rewrite the summary: two modes only, static SSR for the cookie-writing forms and the error page, WebAssembly for every interactive page.
32. **`src/JNotes.Web/Components/App.razor`:** remove the `<ReconnectModal />` block. Change the `boot-failure.js` condition to `RenderModeForPage is not null`. Update the comment at lines 53–57: no circuit any more.
33. **`src/JNotes.Web/Program.cs`.**
    - Delete line 70 (the revalidating provider) and its comment.
    - **UNVERIFIED:** whether `AddRazorComponents()` registers a default server `AuthenticationStateProvider` for static SSR. `AuthorizeRouteView` on `/login`, `/setup` and `/Error` needs one. If `/login` then fails with "no registered service of type AuthenticationStateProvider", add `builder.Services.AddScoped<AuthenticationStateProvider, Microsoft.AspNetCore.Components.Server.ServerAuthenticationStateProvider>();` with the comment "static SSR pages only". `LoginRedirectTests` and every ApiTests sign-in exercise this.
    - Lines 173–175: keep `RouteAssemblies(typeof(Program).Assembly, [])`. Comment: "The server renders only the static SSR pages (Login, Setup, Error) with Web's own router; the browser's router knows the Client pages, so a link from the app to /login is unknown there and becomes a full load."
    - Lines 177–179: `builder.Services.AddRazorComponents().AddInteractiveWebAssemblyComponents();`.
    - Lines 268–271: `app.MapRazorComponents<App>().AddInteractiveWebAssemblyRenderMode().AddAdditionalAssemblies(typeof(JNotes.Client.Routes).Assembly);`.
    - Line 241: remove `|| path.StartsWithSegments("/_blazor")`. Update the comment at lines 234–236 ("and the SignalR circuit endpoint").
34. **Comment-only updates:**
    - `src/JNotes.Web/Auth/CookiePrincipalValidator.cs` summary: runs on every request, including every `/api` call; no circuits exist. Remove the cref to the deleted class.
    - `src/JNotes.Core/Users/ICurrentUserContext.cs` remarks: request scopes only. Keep a one-line warning that a Blazor Server circuit would reintroduce the constructor-timing constraint.
    - `src/JNotes.Client/Routing/RouteAssemblies.cs`, `src/JNotes.Client/Routes.razor`, `src/JNotes.Client/Program.cs` line 11.
    - `src/JNotes.Client/Auth/RedirectToLogin.razor` line 6.
    - `src/JNotes.Client/Components/Dialog.razor` lines 6–7 and `ConfirmDialog.razor` line 4: no dual mode. Keep the guards.
    - `src/JNotes.Client/JNotes.Client.csproj` lines 10–12: BL0016 stays off because every component runs only in the browser.
    - `src/JNotes.Web/wwwroot/css/boot.css` line 2, `src/JNotes.Web/wwwroot/js/ui.js` line 220.
35. **Grep checks,** each of which must come back empty in `src/` (comments included, except the one deliberate `ICurrentUserContext` warning): `InteractiveServer`, `RendererInfo`, `ReconnectModal`, `Revalidating`, `IsServerPage`, `forceLoad` outside `NavigationUnauthorizedHandler`/`RedirectToLogin`/`Login.razor`/`Setup.razor`, and `circuit`. Then run `dotnet build JNotes.slnx` and `dotnet format JNotes.slnx`.

### Phase 4: tests (see the next section)

### Phase 5: docs

36. **`CLAUDE.md`:**
    - **"What this is":** everything interactive is Blazor WebAssembly; `/settings` is no longer Blazor Server.
    - **"Architecture":**
      - Contracts list: add `IAdministrationService` and the admin DTOs and exceptions, `ImageCleanupSchedule`.
      - Web description: drop "the `/settings` Server circuit".
      - The Web-consumes-Core interface list: add `IAdministrationService`.
      - BL0013 note: now "two in `MainLayout`".
      - BL0016 note: no dual-mode components remain.
    - **"ICurrentUserContext gotcha":** reduce to "applies to no component today (all pages are WebAssembly; `/api` and `/mcp` run in request scopes); it would return with any Blazor Server circuit".
    - **"Revalidation":** rewrite as two mechanisms (`CookiePrincipalValidator` on every request, and the client's 401 → `/login`). Remove `JNotesRevalidatingAuthenticationStateProvider`.
    - **"Render-mode split":**
      - Two-row table (static SSR: `/login`, `/setup`, `/Error`; WebAssembly: everything else including `/settings`).
      - Remove `ReconnectModal`, the programmatic cross-mode `forceLoad` rule, and the "Shared layout = dual-mode components" bullet.
      - Keep `RouteAssemblies` described as "browser router = Client pages; static SSR = Web pages; an app link to `/login` force-loads".
    - **"HTTP API":** add the `/api/admin/*` endpoints and new error codes. Replace "Deliberately absent: any admin …" with the two-layer rule (`AdminOnly` policy + `AdministrationService.RequireAdminAsync` on the live row) and "no secret, path or input text in any admin log".
    - **"Authentication and users":**
      - Profile-editing paragraph: the admin path is `PUT /api/admin/users/{id}/profile`. The widget refresh is `AccountRefresher`, not `forceLoad`.
      - "Personal account settings and administration are separate pages": by route and role, both WebAssembly. Replace the handler-id/`AuthorizeView` reasoning with the server checks, the moved rules (Decisions 4–7) and the 403 handling.
    - **Sidebar section:**
      - Remove the dual-mode remarks, `NavMenu`'s `forceLoad`, and "the first load and `/settings`' circuit close nothing for room" (now only the first load).
      - Remove "`NoteTabStrip` and every JS call here are dual-mode …".
      - Mention that `MainLayout` cascades `AccountRefresher`.
    - **Images:** "`SetImageCleanupIntervalDaysAsync` has no Core role check …" becomes "checked by `AdministrationService`". The same goes for `SetPasswordAuthEnabledAsync`.
    - **"Tests":**
      - Add `AdminApiTests`, `HttpAdministrationServiceTests` and `PageHostTests` (ApiTests), plus `AdministrationServiceTests` (Core).
      - The route enumeration now asserts that admin words appear only under `/api/admin` with `AdminOnly`.
      - The UI "Covers" list: `AdministrationTests` (no reload across note ↔ Administration, user management end to end); drop the circuit wording from `ThemeTests`, `SidebarTests`, `WorkspaceTests` and `ShellTests`.
      - `UiSession.GotoInteractiveAsync`: one mode.
37. **`README.md` line 28:** "the whole UI runs in the browser (WebAssembly) over a private same-origin API".
38. **`docs/development.md`:** line 12 (Web no longer hosts a Blazor Server page), lines 22–23 (Administration is WebAssembly over `/api/admin`), lines 25–27 (add `IAdministrationService` to the list).
39. **`docs/running-locally.md` lines 12–13:** remove "Administration … runs on Blazor Server instead and opens a websocket".
40. **`docs/mcp.md` lines 99–102 and 118–119:** remove the `map $http_upgrade` block and the two `Upgrade`/`Connection` header lines and their comment ("Administration uses a WebSocket"). JNotes no longer needs WebSockets. Optionally add one sentence saying so.

## Tests to add or update

**Core (`tests/JNotes.Tests`, real PostgreSQL)**
- **`Users/UserManagementServiceTests.cs`:**
  - `ResetPasswordAsync_refuses_a_member` (line 89): expect `AdminRequiredException`.
  - `DeleteUserAsync_throws_CannotDeleteLastAdminException…` (line 170): a member requester now gets `AdminRequiredException`. Rename it to `DeleteUserAsync_refuses_a_member_requester_and_leaves_the_account_untouched`.
  - Add `DeleteUserAsync_refuses_deleting_the_last_admin`. Create admins A and B; delete B as A (succeeds). Then make the remaining admin's delete unreachable: A deleting A is self. Instead, demote B in the database (`IDbContextFactory<JNotesDbContext>`, set `Role = Member`) and assert that B (now a Member) deleting A gets `AdminRequiredException`, and that A is still there. The last-admin rule stays covered by the concurrency test below.
  - Add `Two_admins_deleting_each_other_at_once_leave_one_admin`: `Task.WhenAll(delete(B by A), delete(A by B))`. Exactly one succeeds, the other throws `AdminRequiredException` (its requester is gone) or `CannotDeleteLastAdminException`, and one admin row remains.
  - Add `UpdateProfileAsync_refuses_a_malformed_new_email` (`InvalidEmailException`, nothing changed) and `UpdateProfileAsync_keeps_an_unchanged_email_even_if_it_is_malformed` (write `Email = "legacy"` through the `DbContext`, then a save with `"legacy"` succeeds).
- **`Integration/ApiTokenServiceTests.cs` line 324:** expect `AdminRequiredException`.
- **`Integration/NoteSharingTests.cs` lines 529 and 546:** create `var admin = await _fixture.CreateUserAsync("admin-" + Guid.NewGuid().ToString("N")[..8], UserRole.Admin);` and pass `admin` as the requester.
- **New `Integration/AdministrationServiceTests.cs`** (uses `CoreServicesFixture`; adds admin and member users with `CreateUserAsync`; switches with `ActAs`; resolves `IAdministrationService` from `_fixture.Scope.ServiceProvider`):
  - A theory over all ten methods: acting as a Member, each throws `AdminRequiredException`, and nothing changed (user count, settings values, a target's password still verifies). The same for a deleted admin (act as a random `Guid`).
  - `GetOverviewAsync` returns the fixture's notes folder and `OidcConfigured == false`. `ListUsersAsync` maps flags (`HasPassword`, `HasOidc` false, `IsAdmin`).
  - `CreateUserAsync`:
    - blank username → `AdminValidationException`;
    - neither password nor email → `AdminValidationException`;
    - a 7-character password → `PasswordPolicyException`;
    - uppercase → `InvalidUsernameException`;
    - a duplicate → `DuplicateUsernameException`;
    - success trims the username and email;
    - `isAdmin: true` creates an Admin.
  - `SetImageCleanupIntervalDaysAsync(366)` and `(-1)` → `AdminValidationException`, and the value is unchanged. `SetPasswordAuthEnabledAsync(false)` without OIDC → `InvalidOperationException`.
  - `UpdateUserProfileAsync` and `ResetUserPasswordAsync` on an unknown id → `UserNotFoundException`. `ResetUserPasswordAsync(me)` → `InvalidOperationException`. `DeleteUserAsync(me)` → `CannotDeleteSelfException`. `DeleteUserAsync(unknown)` completes.
  - `CleanUpImagesNowAsync` returns a result whose `LastRunUtc` is not null.
- **`JsonContractTests`** (Core's): round-trip every new DTO and model through `JNotesJsonContext`.
- **`Images/ImageCleanupScheduleTests.cs`:** no change needed beyond compiling (the namespace moved).

**ApiTests (`tests/JNotes.ApiTests`, run by default)**
- **`ApiAuthTests.cs`:**
  - `Api_endpoint_enumeration_finds_the_expected_routes`: add all ten admin `Display` strings, e.g. `"GET /api/admin/overview"`, `"DELETE /api/admin/users/{id}"`.
  - `Every_non_GET_api_endpoint_requires_the_antiforgery_header`: sign in Admin as well as Alice. Use Admin for routes whose template starts with `/api/admin/`, Alice otherwise.
  - **Replace** `No_api_route_exposes_admin_users_settings_reconcile_rescan_or_cleanup` with `Admin_operations_live_only_under_api_admin_behind_the_admin_policy`. For every route whose literal segments contain `admin`, `users`, `settings`, `reconcile`, `rescan` or `cleanup`, assert that the template starts with `/api/admin/` **and** `GetOrderedMetadata<IAuthorizeData>()` contains `Policy == "AdminOnly"`. Also assert that every `/api/admin/` route has that policy.
  - Add `Every_admin_endpoint_answers_403_to_a_member`: as Alice, with the CSRF token and an empty JSON body, each admin route answers 403 with no `Location`, and the body contains neither the fixture's `NOTES_PATH` nor `"username"`.
  - Add `No_blazor_server_endpoint_is_mapped`: no `RouteEndpoint` pattern starts with `/_blazor`.
  - The anonymous-401 and authorization-metadata tests already cover the new routes; leave them unchanged.
- **`ApiErrorMapperTests.cs`:** add the eight new mappings with status and code.
- **New `AdminApiTests.cs`** (`[Collection(ApiCollection.Name)]`). Use throwaway users for anything that mutates. **Restore global settings in `finally`** (interval to 7, password auth to true). Cases:
  - Overview as Admin: 200, `NotesFolderPath` non-empty, `OidcConfigured` false, `PasswordAuthEnabled` true.
  - Users list contains `admin`/`alice`/`bob`. The raw JSON has no `passwordHash`, `securityStamp` or `oidcSubject` property.
  - Create:
    - success → 200, then the new user signs in through `/login` with that password;
    - each error code: `duplicate_username` (`alice`), `invalid_username` (`Upper`), `invalid_email`, `validation` (no password and no email; blank username), `password_policy` (7 characters), `duplicate_email`.
  - Profile:
    - an admin edits a throwaway Member's name and email → 204 and visible in `GET users`;
    - an unknown id → 404 `user_not_found`;
    - a duplicate email → 409;
    - a malformed email → 400 `invalid_email`.
  - Reset:
    - own id → 400 `invalid_operation`;
    - short → 400 `password_policy`;
    - unknown → 404;
    - success → the target's existing client gets 401 on its next call, and the new password signs in.
  - Delete:
    - own id → 400 `cannot_delete_self`;
    - a throwaway Member → 204, their signed-in client gets 401 next, a repeat DELETE → 204;
    - a throwaway Admin deleted by `admin` → 204.
  - Password auth: `Enabled=false` → 400 `invalid_operation`, and the overview is still true.
  - Interval: 366 → 400 `validation`; 14 → 204, and the overview shows 14 (restored afterwards).
  - Rescan → 200 with non-negative counts. Clean-up → 200 with `LastRunUtc` set.
  - **Demoted admin:** sign in a throwaway Admin, set `Role = Member` through the `DbContext`; `GET /api/admin/users` → 401.
  - **Promoted member:** a Member's old cookie gets 401 after promotion (the cookie validator rejects the role mismatch).
  - **No secrets in logs:** create a user with password `"pw-sentinel-" + Guid` and reset another user's password to a second sentinel. `app.Logs.Records` contains neither sentinel, nor the created username, nor the fixture's notes path.
- **New `HttpAdministrationServiceTests.cs`.** Build `HttpAdministrationService` over a signed-in `ApiTestClient` exactly as `ClientContractTests.ClientForAsync` does. Typed exceptions:
  - `DuplicateUsernameException` (Username set);
  - `InvalidUsernameException`;
  - `AdminValidationException`;
  - `PasswordPolicyException`;
  - `CannotDeleteSelfException`;
  - `UserNotFoundException`;
  - `DuplicateEmailException` (`Email` set);
  - `InvalidOperationException` (lockout).
  As Alice, a Member, `ListUsersAsync` throws `ApiException` with `Status == 403`. As a signed-out client → 401 and the unauthorized handler is called once.
- **New `PageHostTests.cs`:**
  - Anonymous `GET /settings` → 302 to `/login?…`.
  - Alice → 302 to `/access-denied`.
  - Admin → 200 `text/html` whose body contains `"type":"webassembly"` and not `"type":"server"`. **UNVERIFIED:** the exact marker JSON. If it differs, assert on the WebAssembly marker the response actually contains.
  - `POST /_blazor/negotiate` → 404.
- **`PageTabRouteTests.cs`:** delete `Only_Administration_is_a_server_page` (lines 91–98).
- **`ArchitectureTests.cs`:** unchanged (the Client gains no Core reference; the new types are in Contracts).

**Playwright (`tests/JNotes.UiTests`, opt-in)**
- **`Infrastructure/Ui.cs`:** add
  - `public static async Task<string> MarkDocumentAsync(IPage page)`, which sets `window.__jnDoc` to a new GUID and returns it;
  - `public static async Task ExpectSameDocumentAsync(IPage page, string mark)`, which asserts `window.__jnDoc === mark`.
- **New `AdministrationTests.cs`** (1280×800):
  1. **`Switching_between_a_note_tab_and_Administration_does_not_reload_the_page`.**
     - Setup: seed note A. Count `document` requests (`s.Page.Request` with `ResourceType == "document"`) and record websocket URLs. Then `GotoInteractiveAsync("/notes/{A}")` and `mark = MarkDocumentAsync`.
     - Account menu → Administration: the URL is `/settings`, the h1 "Administration" is visible, and the tabs are `["Administration", A]`.
     - Click tab A: the note heading is visible. Click the page tab: Administration is back. Close tab A while it is shown (via its close button): the URL is `/settings`.
     - Sidebar All notes, then Account menu → Administration.
     - Assert `ExpectSameDocumentAsync(mark)`, zero `document` requests after the mark, and no websocket URL containing `/_blazor`.
  2. **`Administration_manages_users_end_to_end`**, as admin.
     - Add user `dora<token>` (Member, password `pw-<guid>`). The row appears.
     - Add the same name again: the error "Username 'dora…' is already taken." appears. Allow `http 409: POST .*/api/admin/users` and the matching `console.error`.
     - Edit profile: the first name "Dora" shows in the Name column.
     - Reset password to a new value: the dialog closes. A fresh anonymous session signs in with the new password.
     - Delete: the row is gone. The whole time the document mark is unchanged.
  3. **`Editing_your_own_row_updates_the_account_widget_without_a_reload`.**
     - Use a throwaway Admin (created as `ThemeTests.CreateUserAsync(UserRole.Admin)` does, signed in through `/login`).
     - On `/settings`, edit your own row's first name to "Ada": the `Ui.AccountToggle` `title` becomes "Ada", and the document mark is unchanged.
  4. **`A_member_is_refused_Administration_in_the_app_too`**, as `app.Bob`.
     - Record requests whose URL contains `/api/admin`.
     - `GotoInteractiveAsync("/")`, then `EvaluateAsync("() => Blazor.navigateTo('/settings')")`.
     - `main.jn-page` shows "You are not authorized to view this page.", there is no "Administration" h1, and zero `/api/admin` requests were made.
- **`RenderModeBoundaryTests.cs`:** rename the class to `AdministrationNavigationTests`, rename the file, and rewrite the summary ("Administration is an ordinary WebAssembly page").
  - Test 1: drop the `/_blazor` `Assert.Contains` (line 40) and assert no `/_blazor` socket after reaching `/settings`. Mark the document after `/` and assert it is unchanged after Administration → All notes.
  - Test 2: keep, and add the document-mark assertion (search from Administration is now in-app).
  - Test 3: keep (update the name, "…in_both_render_modes" → "…_on_every_page").
  - Test 4: keep (the full load still answers a Member with 302 → `/access-denied`), and update the comment.
- **`AccountTests.cs`:**
  - Test 1: rename to `Profile_save_updates_the_name_without_a_reload_and_the_password_change_works_end_to_end`. Mark the document after `GotoInteractiveAsync("/account")`. After the save, expect the "Profile saved." alert, `title` "Carol", and the same document. Update the comment at line 35.
  - Test 2: rename to `Administration_and_My_account_link_to_each_other_in_the_app`. Mark after `/settings` and assert the same document at the end. Fix the comments at lines 97 and 104.
- **`ShellTests.cs`:**
  - Lines 73–74: comment "Both pages" (keep both paths).
  - Replace `Keys_stay_in_the_browser_and_Escape_closes_the_sidebar_overlay_in_the_circuit` with `Escape_closes_the_sidebar_overlay_on_Administration`: drop the websocket counting (lines 121–152) and keep the narrow-viewport `/settings` part (lines 154–156).
  - `Administration_dialogs_open_in_the_circuit` → rename `Administration_dialogs_return_focus` (body unchanged).
- **`SidebarTests.cs` line 204:** rename to `The_rail_works_on_Administration`.
- **`ThemeTests.cs` line 104:** rename to `Admin_theme_toggle_works_on_Administration`.
- **`WorkspaceTests.cs`:** comments at line 317 ("as a slow round trip on /settings would" becomes "as a failing storage would"), line 367 ("In the circuit the write follows the render" → remove), and line 405 ("the Server circuit" → remove). The assertions stay.
- **`NoteTabsTests.cs` `A_narrow_screen_and_Administration_close_nothing_for_room`:** rename to `A_narrow_screen_closes_nothing_for_room_and_Administration_measures_like_a_list`. Keep lines 513–528, and keep `GotoInteractiveAsync("/settings")` plus the `["Administration", .. titles[..7]]` expectation (a full load closes nothing). Then ctrl-click `titles[7]` and `titles[8]`. Now expect:
  - `ExpectNoOverflowAsync`;
  - `Ui.Tab(titles[8])` in the viewport;
  - `Ui.Tab(titles[0])` count 0 (the leftmost note tab was closed for room);
  - the page tab "Administration" still first.
  Assert relative to the measured capacity rather than a hard-coded list.
- **`PageTabTests.cs` `Administration_is_the_page_tab_in_the_circuit`** (line 130): rename to `Administration_is_an_ordinary_page_tab`. Update the comment at line 128 ("loads the document" → "stays in the app"). Replace the second `GotoInteractiveAsync("/settings")` (line 162) with clicking the "Administration" tab. Mark the document after the first `/settings` load and assert it is unchanged at the end. The comment at line 161 becomes "Closing the last note tab lands on Administration in the app".
- **`Infrastructure/UiSession.cs` lines 122–128:** describe one interactive mode.

## Manual verification (for the tester)
1. Build and unit/API tests (needs `jnotes-debug-db` running; never stop, recreate or `down` it):
   ```
   dotnet build JNotes.slnx
   dotnet format JNotes.slnx --verify-no-changes
   dotnet test tests/JNotes.Tests --filter "FullyQualifiedName~AdministrationServiceTests|FullyQualifiedName~UserManagementServiceTests|FullyQualifiedName~NoteSharingTests|FullyQualifiedName~ApiTokenServiceTests|FullyQualifiedName~JsonContractTests"
   dotnet test tests/JNotes.ApiTests
   dotnet test JNotes.slnx
   ```
2. UI tests:
   ```
   JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests --filter "FullyQualifiedName~AdministrationTests|FullyQualifiedName~AdministrationNavigationTests|FullyQualifiedName~AccountTests|FullyQualifiedName~PageTabTests|FullyQualifiedName~NoteTabsTests|FullyQualifiedName~ShellTests|FullyQualifiedName~WorkspaceTests|FullyQualifiedName~SidebarTests|FullyQualifiedName~ThemeTests"
   JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests
   ```
3. Manual run on a throwaway database and folder, never the `jnotes` database:
   ```
   POSTGRES_HOST=localhost POSTGRES_DB=jnotes_allwasm POSTGRES_USER=jnotes POSTGRES_PASSWORD=jnotes \
   NOTES_PATH="$(mktemp -d)/notes" MCP_ENABLED=true \
   ASPNETCORE_URLS=http://localhost:5180 ASPNETCORE_ENVIRONMENT=Development \
   dotnet run --project src/JNotes.Web --no-launch-profile
   ```
   Open http://localhost:5180 and create the admin at `/setup` yourself. Create a note A. Use a window at least 1280px wide with DevTools → Network open, filtered to "Doc" and "WS".
   1. Open A. Open the account menu, then Administration. **Expected:** no new Doc request, no WS connection, no "Loading JNotes…" flash, and the strip shows `Administration | A`.
   2. Click tab A, then the Administration tab, back and forth several times. **Expected:** instant switches, still no Doc or WS entries.
   3. Network: the Administration load shows `GET /api/admin/overview` and `GET /api/admin/users` (200). Every POST, PUT or DELETE under `/api/admin` carries an `X-CSRF-TOKEN` header.
   4. Add a user `member1` (Member, password `password123`), then add it again. **Expected:** "Username 'member1' is already taken." Add a user with no password and no email. **Expected:** "Set a password, an email (for OIDC), or both." Add one with a 5-character password. **Expected:** the length error.
   5. Edit your own row's first name. **Expected:** the sidebar's account name changes at once, with no Doc request. Do the same on My account → Save profile. **Expected:** "Profile saved." and the name updates without a reload.
   6. Reset your own row: the button is disabled. Delete yourself: disabled.
   7. In a private window, sign in as `member1`.
      - Type `/settings` in the address bar. **Expected:** "Access denied".
      - In the console run `fetch('/api/admin/users').then(r => r.status)`. **Expected:** 403.
      - Run `fetch('/api/admin/users', {method:'POST', headers:{'Content-Type':'application/json'}, body:'{"username":"x","isAdmin":true,"password":"password123"}'}).then(r => r.status)`. **Expected:** 403, and no user "x" exists afterwards.
   8. Back as admin, make `member1` an admin. There is no UI for this, so use `psql` on `jnotes_allwasm`: `UPDATE "Users" SET "Role"='Admin' WHERE "Username"='member1';`. Then in the member window click any sidebar item. **Expected:** redirected to `/login` (a 401 on the next API call).
   9. Administration → Security switch, with OIDC not configured. **Expected:** disabled. Rescan now shows counts. Images: enter 400 and Save. **Expected:** the error "Enter a whole number of days from 0 to 365." Enter 7 and Save. **Expected:** success. Clean up now shows a result and the "Last cleanup" time.
   10. Server console: no `Error`-level lines during all of the above, and no line containing `password123`, `member1` or the notes folder path from an admin action (only ids).
   11. A full reload on `/settings` shows "Loading JNotes…" once, then Administration with the h1 focused.

## Acceptance criteria
- No full document load happens when moving in-app between any pages, Administration included. The only full loads are sign-in and sign-out, the session-lost redirect, OIDC, and PDF export in a new tab. The UI suite proves this with the document mark.
- `src/` has no `InteractiveServer`, `ReconnectModal`, `RevalidatingServerAuthenticationStateProvider`, `RendererInfo` or `IsServerPage`, and no `/_blazor` endpoint is mapped.
- Every `/api/admin/*` route:
  - requires `AdminOnly`;
  - answers 401 to anonymous callers and 403 to Members;
  - requires antiforgery on non-GETs;
  - is re-checked in Core against the live row (Core tests prove a Member and a deleted admin are refused by all ten methods).
- `IUserManagementService.DeleteUserAsync`/`ResetPasswordAsync` refuse non-admin requesters. The self-delete, last-admin, self-reset, archive-before-delete and lockout rules still hold.
- No password, username, email or notes path appears in the host logs from admin actions (tested).
- The ArchitectureTests pass (the Client has no Core reference). `dotnet build`, `dotnet format --verify-no-changes`, `dotnet test JNotes.slnx` and the opt-in UI suite pass.
- CLAUDE.md, README.md, `docs/development.md`, `docs/running-locally.md` and `docs/mcp.md` no longer describe a Blazor Server circuit.

## Risks and edge cases
- **Static SSR `AuthenticationStateProvider`** (UNVERIFIED, step 33): if removing the circuit's provider leaves none, `/login`, `/setup` and `/Error` fail at activation. ApiTests sign-ins catch this immediately; the fallback registration is given.
- **The admin UI code now ships in the WebAssembly bundle** that every signed-in user downloads. It contains no secrets, and all authority is on the server. That is acceptable, but nothing may ever be gated by the client alone.
- **The `AdminOnly` policy reads the role claim.** It is safe only because `CookiePrincipalValidator` rejects a cookie whose role differs from the live row on every request. Never cache principals or skip that validator for `/api`.
- **Endpoint ordering:** a Member hitting an admin non-GET gets 403 from authorization before the antiforgery filter runs. That is correct, and it is why the antiforgery enumeration test must use the Admin client.
- **Shared ApiTests fixture state:** the password-auth flag and the image interval are global settings. Tests must restore them in `finally`; never delete or modify `admin`/`alice`/`bob`.
- **The concurrent-delete gate is per process.** That is fine for the single-instance app; document it beside the limiter's note.
- **"Clean up now" runs synchronously in one HTTP request.** On a large installation a reverse proxy timeout (often 60 s) could cut it off. The work continues server-side until cancelled by `RequestAborted`. If needed later, make it fire-and-forget; out of scope now.
- **Tab capacity on Administration changes behaviour** (Decision 15). The rewritten `NoteTabsTests` assertion depends on the measured width; keep it relative.
- **`Settings.razor` must render its h1 before the data loads**, or `WorkspaceTests.A_full_load_focuses_the_page_heading` fails.
- **The `UpdateProfileAsync` email-format check applies to the self-service path too,** but only when the email changes, so Members, who must send their current email back, are unaffected.
- **Moving exceptions changes their namespaces.** Any `catch` in Web's `Setup.razor`/`Login.razor` resolves through the global `JNotes.Contracts.Users` using. Build to confirm.

## Open questions
- **Should admin mutations (create admin, reset password, delete) require a recent sign-in,** as token creation does? Default: **no**. The exposure is unchanged from the circuit, and it would add friction on every admin action. It can be a follow-up.
- **Should an admin-created password follow the 8-character minimum** (Decision 6)? Default: **yes**, consistent with reset and change.
- **Should `/access-denied` stay as the full-load answer to a Member typing `/settings`?** Default: **yes**, unchanged. In-app, the router's "not authorized" message shows instead.

## Out of scope
- `/login`, `/setup`, `/Error` and their static-SSR form flows; `/logout`; `/login/oidc`; the image GET routes; PDF export; `/mcp` and its auth.
- EF Core model and migrations (none needed); `UserRole`'s location; role-changing UI.
- The note pages, note tabs and workspace logic (beyond removing `IsServerPage` and the `RendererInfo` checks), and `NoteTabs` capacity rules.
- Docker files, the debug containers, and the user's `jnotes` database.
- Making image cleanup asynchronous or background-queued.

Key files: `src/JNotes.Contracts/Users/IAdministrationService.cs` (new), `src/JNotes.Contracts/Users/AdminModels.cs` (new), `src/JNotes.Contracts/Users/{AdminRequired,UserNotFound,AdminValidation,ImageCleanupFailed}Exception.cs` (new), `src/JNotes.Contracts/Users/{DuplicateUsername,InvalidUsername,CannotDeleteSelf,CannotDeleteLastAdmin}Exception.cs` (moved), `src/JNotes.Contracts/Images/ImageCleanupSchedule.cs` (moved), `src/JNotes.Contracts/Api/{ApiDtos,ApiRoutes,ApiErrorCodes,JNotesJsonContext}.cs`, `src/JNotes.Core/Administration/AdministrationService.cs` (new), `src/JNotes.Core/Users/UserManagementService.cs`, `src/JNotes.Core/ServiceCollectionExtensions.cs`, `src/JNotes.Web/Api/AdminEndpoints.cs` (new), `src/JNotes.Web/Auth/AuthPolicies.cs` (new), `src/JNotes.Web/Api/{ApiEndpoints,ApiErrorMapper}.cs`, `src/JNotes.Web/Program.cs`, `src/JNotes.Web/Components/{App.razor,PageRenderModes.cs}`, `src/JNotes.Client/Pages/Settings.razor` (new; the Web one is deleted), `src/JNotes.Client/Api/{HttpAdministrationService (new),JNotesApiClient}.cs`, `src/JNotes.Client/Layout/{AccountRefresher.cs (new),MainLayout.razor,NavMenu.razor,PageTabRoute.cs}`, `src/JNotes.Client/Pages/Account.razor`, `src/JNotes.Client/ClientServiceCollectionExtensions.cs`. Deleted: `src/JNotes.Web/Components/Pages/Settings.razor`, `src/JNotes.Web/Components/Layout/ReconnectModal.razor(.css/.js)`, `src/JNotes.Web/Auth/JNotesRevalidatingAuthenticationStateProvider.cs`.
