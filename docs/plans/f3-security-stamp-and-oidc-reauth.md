# Plan: F3, a per-account security stamp in the auth cookie, and a fresh OIDC sign-in before an OIDC-only account sets its first password

Source: finding F3 in `docs/code-reviews/wasm-ui-branch-review.md`. Supersedes the "F3 … Recommended follow-up" bullet under *Out of scope* in `docs/plans/wasm-ui-review-fixes.md` (leave that file and the F3 review text unedited).

Decisions made by the user: scope is **both** part A (security stamp) and part B (fresh OIDC sign-in); a self-service password change **keeps the current session** and signs out all others; cookies issued before this change (no stamp claim) are **rejected**; the column is added by a **new migration** on top of `InitialCreate`.

## Goal
- **Part A.** Changing a password (your own change, a first-time set, or an admin reset) signs out every other session of that account. Your own self-service change keeps the current session signed in.
- **Part B.** An OIDC-only account (no `PasswordHash`) can set its first password only within 10 minutes of a real OIDC sign-in. A leaked 14-day cookie can then no longer be turned into a permanent password.
- **Cutover.** Cookies issued before this change carry no stamp and are rejected, so everyone signs in once more.

## Context found
**Both halves of F3 are confirmed in the code.**
- `src/JNotes.Core/Users/AccountService.cs:35-55`: `ChangeMyPasswordAsync` skips every check when `PasswordHash is null` and then calls `IUserRepository.SetPasswordAsync`.
- `src/JNotes.Web/Auth/CookiePrincipalValidator.cs:17-35` compares only that the user exists and that the role claim matches. It already does one `GetUserByIdAsync` per request (a full `Users` row, `AsNoTracking`). The stamp is a column on that same row, so the check adds **no extra query**.
- `src/JNotes.Web/Auth/JNotesRevalidatingAuthenticationStateProvider.cs:26-47` has the same existence and role check, on a 10-minute timer.

**Sign-in paths.** All build the principal with `JNotes.Core.Users.ClaimsPrincipalFactory.Create(user, authType)` (`src/JNotes.Core/Users/ClaimsPrincipalFactory.cs`, claims `NameIdentifier`/`Name`/`Role`):
- `Components/Pages/Login.razor:103-105` (`IsPersistent = true`)
- `Components/Pages/Setup.razor:118-120`
- `Auth/OidcAccountLinker.cs:55`, which replaces the IdP principal in `OnTokenValidated`. `MapInboundClaims = false`, so the IdP's `auth_time` arrives under its raw name.
- There are no other `SignInAsync` calls in `src/`. The test helpers (`ApiTestClient.LoginAsync`, `UiAppFixture.SignInAsync`, `AccountTests.SignInAsync`) all post the real `/login` form, so they pick up the stamp automatically.

**Password writes.**
- `EfUserRepository.SetPasswordAsync` (`src/JNotes.Core/Users/EfUserRepository.cs:147-158`).
- It is called only from `AccountService` and from `Settings.razor:606` (`ConfirmResetPasswordAsync`, a direct `UserRepository.SetPasswordAsync` with a hard-coded 8-character check and no Core role check).
- The "Reset password" button (`Settings.razor:216`) is enabled on the admin's **own** row too (`isSelf` exists at :198 and is used only for Delete).

**Other things that bear on the design.**
- **Role changes:** nothing in the app changes a role (only tests, through `DbContext`). The existing role-claim comparison already covers a role change, so no rotation on role change.
- **`/login/oidc`** (`Program.cs:243-247`) is always mapped. It calls `Results.Challenge` for the OIDC scheme, which is registered only when `oidcConfigured` (`Program.cs:117-138`). With OIDC off this would throw, so the new button needs a guard.
- **OIDC challenge options in the installed 11.0.0 package** (verified in `~/.nuget/packages/microsoft.aspnetcore.authentication.openidconnect/11.0.0/lib/net11.0/…OpenIdConnect.xml`): `OpenIdConnectChallengeProperties` has `Prompt` and `MaxAge` (with `PromptKey`/`MaxAgeKey`). The options-level `OpenIdConnectOptions.MaxAge`/`Prompt` also exist, but this change must not use those (they would apply to every sign-in).
- **Not documented:** nothing in the XML says the handler validates `auth_time` itself. **UNVERIFIED**, and the design doesn't rely on it.
- **Crypto APIs** (verified in the `Microsoft.NETCore.App.Ref/11.0.0` XML): `RandomNumberGenerator.GetHexString(int, bool)` and `CryptographicOperations.FixedTimeEquals(ReadOnlySpan<byte>, ReadOnlySpan<byte>)`.
- **`TimeProvider`** is registered in Core with `services.TryAddSingleton(TimeProvider.System)` (`ServiceCollectionExtensions.cs:126`). `CoreServicesFixture` overrides it with `TestTimeProvider` (`Clock`, `Advance`).
- **`ICurrentUserContext`** (`src/JNotes.Core/Users/ICurrentUserContext.cs`, only `UserId`) has two implementations: `Web/Auth/AuthenticatedCurrentUserContext.cs` (reads claims in its constructor) and `tests/JNotes.Tests/TestDoubles/TestCurrentUserContext.cs`.

**Contracts, API and tests.**
- `MyAccount` is a positional record (`src/JNotes.Contracts/Users/MyAccount.cs`), constructed only in `AccountService.cs:17`, and already listed in `JNotesJsonContext` (`:35`). No new DTO is needed.
- `ApiErrorCodes` lives at `src/JNotes.Contracts/Api/ApiErrorCodes.cs`; `ApiErrorMapper` at `src/JNotes.Web/Api/ApiErrorMapper.cs`; the client's code-to-exception map is `JNotesApiClient.ToException` (`src/JNotes.Client/Api/JNotesApiClient.cs:155-172`).
- `AccountEndpoints` (`src/JNotes.Web/Api/AccountEndpoints.cs:27-31`) has the password endpoint.
- `/api/session` exposes only the id, name and role claims, so the stamp never reaches the browser.
- **Tests:** `ApiAppFixture.Services` exposes the host's DI, so a test can mint a real auth cookie with the app's own `CookieAuthenticationOptions.TicketDataFormat`. That is how ApiTests and UiTests simulate a recent OIDC sign-in without an IdP, and nothing in the app changes.
  - `CookieHandler` (`tests/JNotes.ApiTests/Infrastructure/CookieHandler.cs`) overwrites any caller `Cookie` header once its jar has cookies, so the minted cookie must be seeded into the jar.
  - `UiSession.Context` (an `IBrowserContext`) is public, so a UI test can call `AddCookiesAsync`.
  - `UiTests` links shared sources with `<Compile Include=… Link=…>` (`JNotes.UiTests.csproj:37`).

**Rules that apply.**
- Client never references Core.
- Web uses only Core interfaces (`IUserRepository` is fine) and no `DbContext`/`File`/Npgsql.
- Dual-mode layout components are untouched.
- The migration is a new one on top of `20261030215725_InitialCreate`, with the startup project = Core.
- ApiTests need the standing `jnotes-debug-db`. Never stop, remove or recreate the debug containers.
- **Uncommitted edits** to `CLAUDE.md`, `src/JNotes.Client/Pages/NoteEditor.razor` and `tests/JNotes.UiTests/SessionLossTests.cs` must survive (if they are still uncommitted when this is executed): edit `CLAUDE.md` only with targeted in-place edits, do not touch the other two files, never run `git stash`, `git checkout -- …`, `git reset` or `git restore`.

## Steps

### Phase 1: Core data and migration (builds on its own)
1. **`src/JNotes.Core/Users/SecurityStamp.cs`** (new, `public static class`).
   - `public const int Length = 32;`
   - `public static string New() => RandomNumberGenerator.GetHexString(Length, lowercase: true);` gives 128 bits from the OS CSPRNG.
   - `public static bool Matches(string? presented, string? stored)`: false if either is null or empty. Otherwise `CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(stored))`.
2. **`src/JNotes.Core/Data/UserAccount.cs`.** Add `public required string SecurityStamp { get; set; }`. Doc comment: rotated whenever the password changes; compared against the cookie claim on every request; never sent to the browser.
3. **`src/JNotes.Core/Data/JNotesDbContext.cs`**, in the `Entity<UserAccount>` block (lines 55-70). Add `entity.Property(e => e.SecurityStamp).HasMaxLength(64).IsRequired();` with no index (lookups are by `Id`).
4. **`src/JNotes.Core/Users/EfUserRepository.cs`.**
   - `CreateUserAsync`: add `SecurityStamp = SecurityStamp.New()` to the initializer.
   - `SetPasswordAsync`: set `user.SecurityStamp = SecurityStamp.New();` next to the hash, so both are saved in one `SaveChangesAsync`.
   - `LinkOidcSubjectAsync` and `UpdateProfileAsync` do **not** rotate. Linking adds a credential and doesn't compromise the others. Rotating there would also invalidate the very principal `OidcAccountLinker` is about to issue from its pre-link `user` snapshot.
5. **`src/JNotes.Core/Users/IUserRepository.cs`.** Update the `SetPasswordAsync` summary: it "also rotates the security stamp, which signs the account out of every existing session".
6. **Migration.** Run `dotnet ef migrations add AddUserSecurityStamp --project src/JNotes.Core --startup-project src/JNotes.Core -o Data/Migrations`. It doesn't connect to a database; do **not** run `database update` against `jnotes`. Then hand-edit the generated `Up`:
   - Replace the generated `defaultValue: ""` on `AddColumn<string>("SecurityStamp", "Users", type: "character varying(64)", maxLength: 64, nullable: false, …)` with `defaultValueSql: "replace(gen_random_uuid()::text, '-', '')"`. `gen_random_uuid()` is built into PostgreSQL 13 and later, uses a strong RNG, and as a *volatile* default it is evaluated **per row** during `ADD COLUMN`, giving each existing row a distinct 32-hex stamp.
   - Immediately after it, add `migrationBuilder.Sql("ALTER TABLE \"Users\" ALTER COLUMN \"SecurityStamp\" DROP DEFAULT;");` so the database matches the model and snapshot, which have no default.
   - Leave `Down` as generated (a `DropColumn`).
   - Do not touch `InitialCreate` or regenerate the baseline.

### Phase 2: Core claims, policy and services
7. **`src/JNotes.Core/Users/JNotesClaimTypes.cs`** (new, public static). `SecurityStamp = "jnotes:security_stamp"` and `AuthenticatedAt = "jnotes:auth_time"` (Unix seconds). Don't use the bare name `auth_time`: the OIDC handler's default claim actions and IdP claims use the raw names.
8. **`src/JNotes.Core/Users/ClaimsPrincipalFactory.cs`.**
   - Change `Create` to `Create(UserAccount user, string authenticationType, DateTimeOffset authenticatedAt)`. Add `new Claim(JNotesClaimTypes.SecurityStamp, user.SecurityStamp)` and `new Claim(JNotesClaimTypes.AuthenticatedAt, authenticatedAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), ClaimValueTypes.Integer64)`.
   - Add `public static DateTimeOffset? GetAuthenticatedAt(ClaimsPrincipal principal)`, which parses the claim (invariant culture) or returns null.
   - Add `public static bool IsCurrent(ClaimsPrincipal principal, UserAccount? user)`. True only if `user` is not null, the `NameIdentifier` equals `user.Id`, the `Role` claim equals `user.Role.ToString()`, and `SecurityStamp.Matches(principal.FindFirst(JNotesClaimTypes.SecurityStamp)?.Value, user.SecurityStamp)`. A missing stamp claim returns false, which is the cutover rejection.
9. **`src/JNotes.Core/Users/RecentAuthentication.cs`** (new, pure static).
   - `public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);`
   - `public static bool IsFresh(DateTimeOffset? authenticatedAt, DateTimeOffset now) => authenticatedAt is { } at && at <= now + TimeSpan.FromMinutes(1) && now - at <= MaxAge;`
   - 10 minutes is enough for an IdP prompt plus typing a password, and short enough that a cookie stolen later is useless.
10. **`src/JNotes.Core/Users/ICurrentUserContext.cs`.** Add `DateTimeOffset? AuthenticatedAt { get; }` with a doc comment ("when the user last actively signed in; for an OIDC sign-in, the IdP's `auth_time`"). Update `tests/JNotes.Tests/TestDoubles/TestCurrentUserContext.cs` in the same phase: `public DateTimeOffset? AuthenticatedAt { get; set; }`.
11. **`src/JNotes.Contracts/Users/ReauthenticationRequiredException.cs`** (new, next to `IncorrectPasswordException`, same shape). Message: "Sign in again to set a password." **`src/JNotes.Contracts/Api/ApiErrorCodes.cs`**: add `public const string ReauthRequired = "reauth_required";`.
12. **`src/JNotes.Contracts/Users/MyAccount.cs`.** Append the positional parameter `bool MustReauthenticateToSetPassword`. It is already in `JNotesJsonContext`, so no new `[JsonSerializable]` is needed. **`IAccountService.cs`**: document the new exception on `ChangeMyPasswordAsync` ("an account with no password must have signed in within `RecentAuthentication.MaxAge`"); write the cref as plain text, because Contracts can't see Core.
13. **`src/JNotes.Core/Users/AccountService.cs`.**
    - Add a `TimeProvider timeProvider` constructor parameter.
    - `GetMyAccountAsync`: pass `user.PasswordHash is null && !RecentAuthentication.IsFresh(currentUser.AuthenticatedAt, timeProvider.GetUtcNow())` as the last argument.
    - `ChangeMyPasswordAsync`: keep the length check first. After loading the user: if `PasswordHash is null`, throw `ReauthenticationRequiredException` unless the freshness check passes; otherwise keep the existing current-password check, unchanged. Then `SetPasswordAsync`, which now also rotates the stamp.
14. **`src/JNotes.Core/Users/IUserManagementService.cs` and `UserManagementService.cs`.** Add `Task ResetPasswordAsync(Guid targetUserId, Guid requestingUserId, string newPassword, CancellationToken cancellationToken = default)`.
    - Throws `InvalidOperationException` if the requester isn't an Admin ("Only an admin can reset a password.").
    - Throws `InvalidOperationException` if target == requester ("Change your own password from My Account.").
    - Throws `PasswordPolicyException` if `newPassword.Length < PasswordRules.MinLength`.
    - Does nothing if the target no longer exists. Otherwise calls `_userRepository.SetPasswordAsync(targetUserId, newPassword, ct)`, which rotates the stamp and signs the target out everywhere.
    - Why: service-layer authorization, consistent with `UpdateProfileAsync`. It also closes the parallel hole of an admin's stolen cookie resetting the admin's *own* password with no current-password check, and avoids the admin signing themselves out from inside the circuit.

### Phase 3: Web
15. **`src/JNotes.Web/Auth/CookiePrincipalValidator.cs`.**
    - On an unparsable id: reject **and** sign out (today it only rejects).
    - Then `GetUserByIdAsync` (the same single query as today) and `if (!ClaimsPrincipalFactory.IsCurrent(context.Principal!, user))` reject plus `SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme)`.
    - Update the class comment: it now also checks the security stamp, and it still makes one row read per request.
    - **No redirect loop:** a rejected principal makes the request anonymous and the sign-out deletes the cookie. `/login` and `/setup` are `[AllowAnonymous]` static SSR and render normally. `/api/session` is anonymous and answers `IsAuthenticated: false`. The WASM pages then go to `/login` once.
16. **`src/JNotes.Web/Auth/JNotesRevalidatingAuthenticationStateProvider.cs`.** Replace the role check with `return ClaimsPrincipalFactory.IsCurrent(authenticationState.User, user);` and update the comments to say "deleted, role changed or password changed".
17. **`src/JNotes.Web/Auth/AuthenticatedCurrentUserContext.cs`.** In the constructor, also read `_authenticatedAt = ClaimsPrincipalFactory.GetAuthenticatedAt(httpContext.User);` and expose it as `AuthenticatedAt`.
18. **`src/JNotes.Web/Auth/SessionCookie.cs`** (new, `internal static`). Add `ReissueAsync(HttpContext context, IUserRepository users, TimeProvider time, CancellationToken ct)`:
    - Read the user id from `context.User`, reload with `GetUserByIdAsync`, and return if null.
    - Build `ClaimsPrincipalFactory.Create(user, CookieAuthenticationDefaults.AuthenticationScheme, ClaimsPrincipalFactory.GetAuthenticatedAt(context.User) ?? time.GetUtcNow())`. Carrying over the original sign-in time means a re-issue never refreshes freshness.
    - Call `context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, new AuthenticationProperties { IsPersistent = true })`.
    - Doc comment: called inside the request whose cookie validator has already passed. Once `SignInAsync` has run, the handler skips its sliding-expiration rewrite of the old ticket. That rests on recalled framework behaviour, so the `…keeps_the_current_session…` test pins it. The antiforgery token stays valid because it is bound to `NameIdentifier`, which doesn't change.
19. **`src/JNotes.Web/Api/AccountEndpoints.cs`.** Have `MapPost("/account/password", …)` also take `IUserRepository users, TimeProvider time, HttpContext context`. After `ChangeMyPasswordAsync`, `await SessionCookie.ReissueAsync(context, users, time, cancellationToken);` and then return `NoContent()`.
20. **`src/JNotes.Web/Api/ApiErrorMapper.cs`.** Add `ReauthenticationRequiredException => (StatusCodes.Status403Forbidden, ApiErrorCodes.ReauthRequired)`. Its message is fixed and user-facing, so it fits the class's contract.
21. **`Login.razor` and `Setup.razor`.** Add `@inject TimeProvider TimeProvider` and pass `TimeProvider.GetUtcNow()` as `authenticatedAt` to `ClaimsPrincipalFactory.Create`.
22. **`src/JNotes.Web/Auth/OidcAccountLinker.cs`.**
    - Before the principal is replaced: `var now = RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();`.
    - Parse `principal.FindFirst("auth_time")?.Value` with `long.TryParse(…, NumberStyles.Integer, CultureInfo.InvariantCulture, …)` into `DateTimeOffset.FromUnixTimeSeconds`.
    - `authenticatedAt` = that value clamped to `<= now`, or `now` if it is absent or unparsable.
    - Pass it to `Create`. Comment: an SSO reuse reports the original, older `auth_time`, so only a real re-prompt makes it fresh.
23. **`src/JNotes.Web/Program.cs`, `/login/oidc`.**
    - Signature `(string? returnUrl, bool? reauth)`.
    - If `!oidcConfigured`, return `Results.Redirect("/login")`.
    - Build `var properties = new OpenIdConnectChallengeProperties { RedirectUri = LocalUrl.OrHome(returnUrl) };` and, if `reauth == true`, set `properties.Prompt = "login"; properties.MaxAge = TimeSpan.Zero;` (sends `prompt=login&max_age=0`).
    - Return `Results.Challenge(properties, [OpenIdConnectDefaults.AuthenticationScheme])`. Keep `.AllowAnonymous()`.
    - `oidcConfigured` is already a top-level local in scope.
24. **`src/JNotes.Web/Components/Pages/Settings.razor`.**
    - Reset button (:216): add `Disabled="@isSelf"` and `title="@(isSelf ? "Change your own password from My Account" : null)"`.
    - `ConfirmResetPasswordAsync` (:598-608): keep the up-front length check, using `PasswordRules.MinLength` instead of the literal 8. Call `await UserManagementService.ResetPasswordAsync(_resetPasswordTarget!.Id, CurrentUser.UserId, _resetPasswordValue);`. Catch `InvalidOperationException` and `PasswordPolicyException` into `_resetPasswordError`.
    - In the reset dialog body (around :277-286), add a line: "This signs @_resetPasswordTarget?.Username out of every session."
    - No new injections: `UserManagementService` and `CurrentUser` are already injected.

### Phase 4: Client
25. **`src/JNotes.Client/Api/JNotesApiClient.cs` `ToException`.** Add `ApiErrorCodes.ReauthRequired => new ReauthenticationRequiredException(),`.
26. **`src/JNotes.Client/Pages/ChangePassword.razor`.**
    - Add `private bool _mustReauthenticate;`, set from `_me?.MustReauthenticateToSetPassword == true` in `OnInitializedAsync`.
    - When true, render instead of the `EditForm`: a `MudAlert Severity="Severity.Info"` ("For your security, sign in again before setting a password."); a `MudButton Variant="Variant.Filled" Color="Color.Primary" Href="@ReauthUrl"` ("Sign in again"); the existing Cancel link to `/account`.
    - `private const string ReauthUrl = "/login/oidc?reauth=true&returnUrl=%2Faccount%2Fchange-password";` (leading-slash `returnUrl`, as `LocalUrl.OrHome` requires). `/login/oidc` is not a WASM route, so the router does a full load, as with every cross-mode link.
    - In `SubmitAsync`, add `catch (ReauthenticationRequiredException) { _mustReauthenticate = true; }` for when the window expires while typing.

### Phase 5: Docs (targeted edits only; preserve any uncommitted CLAUDE.md changes)
27. **`CLAUDE.md`, "Revalidation".** Both server mechanisms now also compare a per-account **security stamp**: `Users.SecurityStamp`, 32 hex chars, CSPRNG; claim `jnotes:security_stamp`; constant-time compare in `ClaimsPrincipalFactory.IsCurrent`; folded into the existing per-request row read. Rotated by `IUserRepository.SetPasswordAsync`, so any password change signs out all sessions, and the self-service endpoint re-issues the caller's cookie (`SessionCookie.ReissueAsync`). Cookies without the claim are rejected. Not rotated on OIDC link or profile edits; role changes are caught by the role claim.
28. **`CLAUDE.md`, "Authentication and users".** Rewrite the "Self-service password change…" bullet: an OIDC-only account needs `RecentAuthentication.IsFresh` (10 min, `jnotes:auth_time` = the IdP `auth_time` or the sign-in time), otherwise `ReauthenticationRequiredException` → 403 `reauth_required`, plus `MyAccount.MustReauthenticateToSetPassword`; ChangePassword's "Sign in again" link goes to `/login/oidc?reauth=true`, which sends `prompt=login&max_age=0`; admin reset now goes through `IUserManagementService.ResetPasswordAsync` (role, self and length checks in Core; disabled on your own row). Add `reauth_required` to the `ApiErrorCodes` list in the "HTTP API → Errors" bullet. Remove any wording that calls F3 "accepted".
29. **`docs/authentication.md`, "Sessions, the API and revalidation".** Add a paragraph: changing a password signs out every other session, keeping the current one; an admin reset signs the user out everywhere; an OIDC-only user who sets a first password is first sent back to the IdP to sign in again; after upgrading to this version everyone signs in once more; freshness relies on the IdP honouring `prompt=login`/`max_age=0` or sending an accurate `auth_time`. Line 12: note that admins change their own password from My Account.

## Tests to add or update

**Shared helper.** New `tests/JNotes.ApiTests/Infrastructure/TestAuthCookie.cs`, namespace `JNotes.Tests.Infrastructure`, linked into `tests/JNotes.UiTests/JNotes.UiTests.csproj` with `<Compile Include="..\JNotes.ApiTests\Infrastructure\TestAuthCookie.cs" Link="Infrastructure\TestAuthCookie.cs" />`.
- `public static (string Name, string Value) Create(IServiceProvider services, ClaimsPrincipal principal)`: takes `IOptionsMonitor<CookieAuthenticationOptions>.Get(CookieAuthenticationDefaults.AuthenticationScheme)`; builds `new AuthenticationTicket(principal, new AuthenticationProperties { IsPersistent = true, IssuedUtc = now, ExpiresUtc = now.AddHours(1) }, scheme)`; returns `(options.Cookie.Name!, options.TicketDataFormat.Protect(ticket))`.
- `ForUserAsync(IServiceProvider, Guid userId, DateTimeOffset authenticatedAt)`: loads the user via `IUserRepository` and uses `ClaimsPrincipalFactory.Create`.
- `WithoutStamp(Guid id, string name, string role)`: a hand-built `ClaimsIdentity("Cookies")` with only the three legacy claims.
- This mints a cookie with the app's own data-protection keys. It is test-only, and the app is unchanged.

**ApiTests infrastructure.**
- `CookieHandler`: add `public void Add(Uri uri, Cookie cookie) => _cookies.Add(uri, cookie);`.
- `ApiAppFixture`: `CreateClientWithCookie(string name, string value)` seeds the jar; `CreateOidcOnlyUserAsync()` → `CreateUserAsync(..., email: unique, password: null)` and returns `ApiUser(id, name, "")`.
- `ApiTestClient`: `public static async Task<ApiTestClient> FromCookieAsync(ApiAppFixture fixture, ApiUser user, string name, string value)` seeds and then calls `RefreshSessionAsync`.

**`tests/JNotes.Tests` (xUnit; the integration classes need PostgreSQL).**
- New `Users/SecurityStampTests` (unit): `New_returns_32_lowercase_hex_characters`; `New_returns_a_different_stamp_each_time`; `Matches_only_an_identical_stamp` (null, empty, different length, different case, equal).
- New `Users/ClaimsPrincipalFactoryTests` (unit): `Create_adds_the_security_stamp_and_authenticated_at_claims`; `GetAuthenticatedAt_round_trips_and_is_null_without_the_claim`; `IsCurrent_accepts_a_principal_for_the_same_user_role_and_stamp`; `IsCurrent_rejects_a_missing_user`; `IsCurrent_rejects_a_principal_without_a_stamp`; `IsCurrent_rejects_a_stale_stamp`; `IsCurrent_rejects_a_changed_role`.
- New `Users/RecentAuthenticationTests` (unit): `Is_fresh_just_after_sign_in`; `Is_not_fresh_after_MaxAge`; `Is_not_fresh_when_unknown`; `Is_not_fresh_when_far_in_the_future`.
- `Users/EfUserRepositoryTests`: `CreateUserAsync_gives_every_account_its_own_security_stamp`; `SetPasswordAsync_rotates_the_security_stamp`; `LinkOidcSubjectAsync_and_UpdateProfileAsync_keep_the_security_stamp`.
- New `Users/SecurityStampMigrationTests` (integration): `Upgrading_from_InitialCreate_gives_existing_users_distinct_stamps`. Steps: `TestPostgresDatabase.CreateAsync()`, a `JNotesDbContext` over `UseNpgsql`, `db.GetService<IMigrator>().MigrateAsync("20261030215725_InitialCreate")`. Insert two `Users` rows with raw SQL, using the column list from `InitialCreate.cs`. Run `MigrateAsync()` to latest, then assert both stamps are 32 lowercase hex and different, and that `column_default` in `information_schema.columns` is null.
- `Integration/AccountServiceTests`: rename and update `ChangeMyPasswordAsync_sets_a_password_on_an_oidc_only_account_without_a_current_one` → `…_after_a_recent_sign_in` (set `AuthenticatedAt = _fixture.Clock.GetUtcNow()`). Add `ChangeMyPasswordAsync_refuses_an_oidc_only_account_without_a_recent_sign_in` (null, and 11 minutes old via `Clock.Advance`; expect `ReauthenticationRequiredException`, and the account still has no password); `ChangeMyPasswordAsync_ignores_sign_in_age_when_a_password_exists`; `ChangeMyPasswordAsync_rotates_the_security_stamp`; `GetMyAccountAsync_reports_MustReauthenticateToSetPassword` (OIDC-only stale → true; fresh → false; has a password → false). Needs a fixture hook: `CoreServicesFixture.SetAuthenticatedAt(DateTimeOffset?)`.
- `Users/UserManagementServiceTests`: `ResetPasswordAsync_sets_the_password_and_rotates_the_target_stamp`; `ResetPasswordAsync_refuses_a_member`; `ResetPasswordAsync_refuses_your_own_account`; `ResetPasswordAsync_refuses_a_short_password`.

**`tests/JNotes.ApiTests` (TestServer + PostgreSQL).**
- New `SecurityStampTests` (`[Collection(ApiCollection.Name)]`):
  - `Changing_the_password_signs_out_every_other_session`: two `SignInAsync` clients for one throwaway user; A changes the password; B's `GET /api/notes` is 401 with no `Location`, and B's `/api/session` is anonymous.
  - `Changing_the_password_keeps_the_current_session_signed_in`: the 204 carries a `Set-Cookie` for the auth cookie; then A's `GET /api/notes` is 200, and `POST /api/notes` with A's **existing** CSRF token is 201.
  - `An_admin_password_reset_signs_the_target_out_everywhere`: target signed in twice, plus an admin client. `IUserManagementService.ResetPasswordAsync(target, app.Admin.Id, …)` through `app.Services`. Both target clients get 401; the admin client still gets 200.
  - `A_cookie_without_a_security_stamp_is_401`: `TestAuthCookie.WithoutStamp` for Alice gives 401 on `/api/notes`, and the response clears the auth cookie.
  - `A_cookie_with_a_stale_security_stamp_is_401`
  - `A_stamp_less_cookie_does_not_redirect_loop_on_login_or_session`: `GET /login` is 200 (not 302), and `GET /api/session` is 200 with `IsAuthenticated == false`.
- `AccountApiTests`:
  - `An_oidc_only_account_without_a_recent_sign_in_gets_403_reauth_required`: minted with `authenticatedAt = now - 1h`. `GET /api/account` has `MustReauthenticateToSetPassword` true; the POST is 403 `reauth_required`; `VerifyPasswordAsync` is still null.
  - `An_oidc_only_account_that_signed_in_recently_may_set_a_first_password`: minted now; 204; `HasPassword` true; the real `/login` form accepts the new password.
- `ApiErrorMapperTests.Mapped`: add `{ new ReauthenticationRequiredException(), 403, ApiErrorCodes.ReauthRequired }`.
- `ClientContractTests`: `Setting_a_first_password_without_a_recent_sign_in_throws_ReauthenticationRequiredException`. Split out a `ClientFor(ApiTestClient signedIn)` overload so a cookie-minted client can be used.
- `RedirectAndLogoutTests`: `Login_oidc_without_oidc_configured_redirects_to_login`. `GET /login/oidc?reauth=true&returnUrl=%2Faccount` gives 302 with `Location: /login`.
- The existing `Changing_the_password_checks_the_current_one_and_the_minimum_length`, `A_role_change_invalidates_the_old_cookie` and `A_deleted_users_next_call_is_401` must stay green unchanged.

**`tests/JNotes.UiTests/AccountTests` (Playwright, opt-in).** Create the OIDC-only user with `IUserRepository.CreateUserAsync(name, Member, email, password: null)` and add the minted cookie with `s.Context.AddCookiesAsync([new Cookie { Name = …, Value = …, Url = app.BaseUrl }])`.
- `An_oidc_only_account_is_asked_to_sign_in_again_before_setting_a_password` (auth time 1 h ago): `GotoInteractiveAsync("/account/change-password")`; expect the "For your security, sign in again before setting a password." alert; expect the link "Sign in again" to have href `/login/oidc?reauth=true&returnUrl=%2Faccount%2Fchange-password`; expect `GetByLabel("New password")` count 0; click it; expect the URL to end at `/login` (OIDC is off in the fixture).
- `An_oidc_only_account_that_just_signed_in_sets_its_first_password` (auth time now): no "Current password" field; fill New and Confirm, submit, land on `/account`; a fresh anonymous context signs in through `/login` with the new password.

## Manual verification (for the tester)
Never stop, remove or recreate `jnotes-debug-db`, `jnotes-debug-pdf` or `jnotes-debug-ollama`, and never use the `jnotes` database or `App_Data`.

1. `dotnet build JNotes.slnx` must have no warnings, and `dotnet format JNotes.slnx --verify-no-changes` must be clean.
2. Focused tests:
   - `dotnet test tests/JNotes.Tests --filter "FullyQualifiedName~SecurityStamp|FullyQualifiedName~ClaimsPrincipalFactoryTests|FullyQualifiedName~RecentAuthenticationTests|FullyQualifiedName~EfUserRepositoryTests|FullyQualifiedName~AccountServiceTests|FullyQualifiedName~UserManagementServiceTests"`
   - `dotnet test tests/JNotes.ApiTests` (all of it; the auth change touches every class).
3. Full suites:
   - `dotnet test JNotes.slnx`: green, with UI tests Skipped.
   - `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests`: all green, including `AccountTests` and `SessionLossTests`.
4. Scratch instance:
   ```
   S=$(mktemp -d); POSTGRES_HOST=localhost POSTGRES_DB=jnotes_scratch_f3 POSTGRES_USER=jnotes POSTGRES_PASSWORD=jnotes NOTES_PATH=$S/notes DATA_PROTECTION_KEYS_PATH=$S/keys ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5199 OLLAMA_URL= dotnet run --project src/JNotes.Web --no-launch-profile
   ```
   Open http://localhost:5199/setup and create `admin` / `admin@example.com` / `Test1234`. In Administration, add a Member `bob` with password `BobPass123`.
   - **Other sessions signed out.** Sign in as bob in Chrome (window 1) and in an incognito window (window 2). In window 1, use My Account → Change password (`BobPass123` → `BobPass456`); you land on My Account, still signed in. In window 2, click All Notes: you go to `/login`. Window 1 keeps working: create a note.
   - **Admin reset.** Bob is signed in in window 2 again. The admin resets bob's password in Administration (the dialog says this signs bob out of every session). In window 2, the next click goes to `/login`. The admin's own row has "Reset password" disabled, with a tooltip.
   - **Cookie from before the upgrade (optional).** Start a build from the commit before this change (via `git worktree add`, never touching the working tree) on a second scratch DB, sign in, stop it, then start the new build with that DB and the **same** `DATA_PROTECTION_KEYS_PATH`. This also exercises the migration on existing rows. Reload `/`: one redirect to `/login`, no loop, no `crit` in the server log. Remove the worktree afterwards.
   - **`/login/oidc` without OIDC:** `curl -s -o /dev/null -D - "http://localhost:5199/login/oidc?reauth=true&returnUrl=%2Faccount"` (a GET: HEAD gives 404 on minimal-API GET routes) gives `302`, `Location: /login`.
   - **Cleanup:** stop the app, `rm -rf $S`, `docker exec jnotes-debug-db dropdb -U jnotes jnotes_scratch_f3` (and the `_old` database if created).
5. **OIDC checks.** Unavailable without an IdP; must be done manually by someone who has one (e.g. Authentik with `OIDC_*` set on the scratch instance):
   1. An admin pre-creates an OIDC-only account with an email, and you sign in with the IdP.
   2. More than 10 minutes after the IdP login, `/account/change-password` shows "Sign in again" and no form.
   3. Click it. In DevTools, the `/login/oidc?reauth=true…` 302 `Location` to the IdP contains `prompt=login` and `max_age=0`, and the IdP asks for credentials.
   4. You return to `/account/change-password` with the New/Confirm form, and setting a password works.
   5. Note whether the IdP's id_token includes `auth_time`.

## Risks and edge cases
- **Everyone is signed out once** at deploy, by design. Open WASM tabs go to `/login` on their next action, and an open `/settings` circuit goes within 10 minutes.
- **In-flight requests during your own change.** A request sent with the old cookie before the 204 arrives (for example a Recent refresh) gets 401 and redirects to `/login`. The window is tiny, because ChangePassword only navigates after the response.
- **An admin's other `/settings` tab** still holds the pre-change principal after they change their own password in My Account, so it is bounced to `/login` within 10 minutes even though the browser's cookie is valid. Acceptable.
- **IdP compliance.** Freshness relies on the IdP honouring `prompt=login`/`max_age=0`, or on it sending an accurate `auth_time`. An IdP that sends no `auth_time` falls back to the callback time, so a silent SSO round trip would count as fresh. An attacker holding only the JNotes cookie still can't complete an IdP round trip as the victim. Document this in `docs/authentication.md`.
- **Re-auth as a different IdP user** signs the browser in as whichever JNotes account that maps to. That is correct behaviour.
- **Sign-out loop safety** depends on `/login`, `/setup` and `/api/session` staying anonymous. The new ApiTest pins `/login` and `/api/session`.
- **Antiforgery after re-issue** rests on the token binding to `NameIdentifier`, which doesn't change, and the handler not rewriting the old ticket after `SignInAsync`. Both are recalled framework behaviour and are pinned by `Changing_the_password_keeps_the_current_session_signed_in`.
- **The interface change** to `ICurrentUserContext`, `MyAccount` and `IUserManagementService` breaks compilation of any implementation or constructor call missed. The build catches it, and there are no other implementations today.
- **Migration** needs PostgreSQL 13 or later for `gen_random_uuid()`. Compose uses 18.
- **Turning password login off** in Security does not end existing password-login sessions. Unchanged and out of scope.

## Open questions
- **Disabling "Reset password" on the admin's own row and enforcing it in Core.** It goes slightly beyond F3's wording. Recommended default: do it as planned (it closes the same class of hole for admins). If rejected, keep the self-reset but sign the admin out with `NavigateTo("/login", forceLoad: true)` after it.
- **Re-auth window.** Recommended default: 10 minutes (`RecentAuthentication.MaxAge`). 5 minutes is stricter but risks IdP clock or typing time.

## Out of scope
- **Do not touch:** the F3 text in `docs/code-reviews/wasm-ui-branch-review.md`, and `docs/plans/wasm-ui-review-fixes.md`.
- **Not added:** a "sign out everywhere" button, rotation on role, email or OIDC-link changes, rate limiting, any `/api` admin endpoint, or ending sessions when password login is disabled.
- **Never:** regenerate or edit `InitialCreate`, run `dotnet ef database update` against `jnotes`, or touch the debug containers.
