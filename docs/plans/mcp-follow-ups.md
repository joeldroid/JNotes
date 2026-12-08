# Plan: MCP follow-ups (password-attempt limits, Connected agents on phones, a real MCP server version, claude.ai connectors)

## Goal
Close the four follow-ups left after `docs/plans/mcp-agent-access.md`:
1. Limit password guessing at `/login`, at the current-password check when you change your own password, and at token creation. This reverses the earlier "no rate limiting" parity decision.
2. Stop `/account/agents` from overflowing sideways at 390px.
3. Make `/mcp` report the release version instead of `1.0.0.0`.
4. Decide how claude.ai connects. The research below found that claude.ai custom connectors now accept a fixed `Authorization` request header, so the existing `jnt_` tokens should already work there. The recommendation is to document that and **not** build an OAuth authorization server. OAuth stays a separate, gated phase.

## Context found

**Repo rules that apply:**
- Configuration comes only from environment variables. New tunables follow the `McpRateLimitOptions` precedent: an options class that tests override through `ApiAppFixture.ConfigureHostServices`, with no environment variable.
- Contracts has no runtime packages. Client never references Core. Web never touches files or EF Core.
- A new `ApiErrorCodes` value needs `JNotesApiClient.ToException` handling. `ApiProblem` is already in `JNotesJsonContext`, so a new code needs no new DTO.
- UI tests fail on any 4xx unless the test calls `UiSession.Allow(...)`, and on any Error-level log.
- Never touch the `jnotes` database or the `jnotes-debug-*` containers.

**Password checks today** (all three go through `IUserRepository.VerifyPasswordAsync`, `src/JNotes.Core/Users/EfUserRepository.cs:122-133`):
- `src/JNotes.Web/Components/Pages/Login.razor:92-106`: static SSR `HandleLoginAsync`. It sets `_loginError = "Invalid username or password."` and answers 200. `HttpContext` is a cascading parameter.
- `src/JNotes.Core/Users/AccountService.cs:67` (`ChangeMyPasswordAsync`, which throws `IncorrectPasswordException`).
- `src/JNotes.Core/Agents/ApiTokenService.cs:57` (`CreateAsync`, same exception).
- `EfUserRepository.VerifyPasswordAsync` returns at once for an unknown username, without hashing. That timing difference already reveals whether a username exists.
- Usernames are compared case-insensitively by the database's ICU collation `jnotes_case_insensitive`. `UserValidation.IsLowercase` (`UserValidation.cs:27`) is the only rule on characters, so Unicode is allowed. `ToLowerInvariant()` alone can therefore disagree with the collation (for example a soft hyphen or a zero-width space, which the collation ignores, or a fullwidth letter, which it treats as the ordinary one).
- `UserManagementService.ResetPasswordAsync` (`src/JNotes.Core/Users/UserManagementService.cs:76-101`) is the admin reset.
- DI: `ServiceCollectionExtensions.cs:154-158` registers `IUserRepository` scoped and `PasswordHasher<UserAccount>` as a singleton. `TimeProvider` is `TryAddSingleton` (line 104). `CoreServicesFixture` replaces it with `TestTimeProvider` (`tests/JNotes.Tests/TestDoubles/TestTimeProvider.cs`).

**API error path:**
- `ApiErrorMapper.Map` (`src/JNotes.Web/Api/ApiErrorMapper.cs:18-31`) feeds `ApiExceptionFilter` (`ApiExceptionFilter.cs:26-37`). The filter's comment says it "deliberately sets no headers", which is about `Cache-Control`.
- `ApiErrorCodes` lives in `src/JNotes.Contracts/Api/ApiErrorCodes.cs`.
- `JNotesApiClient.ToException` is at `src/JNotes.Client/Api/JNotesApiClient.cs:155-172`.
- `ChangePassword.razor:122-138` has **no catch-all**, so an unknown `ApiException` there would crash the app.
- `AgentAccess.razor:285-305` falls back to `"Couldn't create the token: …"`.

**Pipeline** (`src/JNotes.Web/Program.cs`):
- `UseStatusCodePagesWithReExecute` is at line 193. It skips any response that has a content type, so a rendered Razor page with status 429 should not be replaced. A test must confirm this.
- `/api` and `/mcp` opt out of status-code pages at lines 194-209.
- There is no `UseForwardedHeaders`. `docker-compose.yml:36-39` has a commented-out `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, documented in `docs/authentication.md:105-110` for OIDC. That framework switch trusts `X-Forwarded-For` from **any** sender.
- The MCP limiter precedent is `src/JNotes.Web/Mcp/McpRateLimiter.cs`.

**Tests that rely on today's password behaviour:**
- `TestServer` leaves `Connection.RemoteIpAddress` null. The UI tests connect from 127.0.0.1.
- Existing wrong-password tests make 1-3 failures per user: `SmokeTests.cs:30`, `AccountTests`, `AgentAccessTests.cs:40-46`, `AccountApiTests.cs:121`, `AgentTokenApiTests.cs:121-129`, `ClientContractTests.cs:222`, `HttpApiTokenServiceTests.cs:63`, `AccountServiceTests.cs:93`, `ApiTokenServiceTests.cs:189-191`.
- `ApiTestClient.LoginAsync` (`tests/JNotes.ApiTests/Infrastructure/ApiTestClient.cs:50-94`) posts the real form and throws unless the response is a redirect.

**Docs that state "no rate limiting":** `CLAUDE.md:285` and `docs/authentication.md:48-49`.

**Connected agents page:**
- Markup: `src/JNotes.Client/Pages/AgentAccess.razor`. The one-time alert is at lines 36-54 and the table at 69-117.
- The table has `<caption class="jn-visually-hidden">` (line 71) and `<th><span class="jn-visually-hidden">Actions</span></th>` (line 79).
- `.jn-visually-hidden` is `position: absolute` (`wwwroot/css/controls.css:539-549`).
- `.jn-table-scroll { overflow-x: auto }` (`settings.css:78-80`) is **not positioned**, so an absolutely positioned descendant escapes the scroll box and adds to the page's own scroll width.
- The Settings user table (`Settings.razor:171`) uses the same wrapper without hidden spans and has not been reported.
- Other relevant rules: `.jn-copy-row` is a non-wrapping flex row (`agents.css:16-25`), `.jn-secret` (`agents.css:28-34`), `.jn-alert-body { min-width: 0 }` (`controls.css:277-281`), `.jn-setrow` (`controls.css:503-522`), `.jn-setrow-control` (`settings.css:32-38`).
- `.jn-page` is the scroller. At 390px it has 24px side padding (`shell.css:336-341`), and `.jn-shell` has `overflow: hidden`.
- No UI test measures horizontal overflow today. `NoteTabsTests.cs:554` has a `scrollWidth` idiom to copy.

**Versioning:**
- `Directory.Build.props` has no `<Version>`, so the SDK default `1.0.0` applies.
- `Program.cs:124` sets `ServerInfo = new() { Name = "jnotes", Version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "1.0.0" }`, which gives `1.0.0.0`.
- Releases are GitHub Releases tagged `X.Y.Z` (`.github/workflows/docker-publish.yml:50-62`, `docs/development.md:116-126`). The tag only names the Docker image: `Dockerfile:22` publishes without a version and `.git` is not copied into the image.
- `McpTestClient.InitializeAsync` returns the `initialize` result (`tests/JNotes.ApiTests/Infrastructure/McpTestClient.cs:68`).
- CI (`ci.yml`) runs only when `src/` changes.

**Research for item 4** (fetched 2026-12-08):
- **MCP authorization spec, current revision 2026-07-28** (https://modelcontextprotocol.io/specification/latest/basic/authorization):
  - Authorization is OPTIONAL. When supported, servers MUST serve Protected Resource Metadata (RFC 9728) with at least one entry in `authorization_servers`.
  - The authorization server MUST implement OAuth 2.1 and serve RFC 8414 or OIDC discovery metadata.
  - Clients MUST send the RFC 8707 `resource` parameter. Servers MUST check that each token's audience is this server.
  - Client ID Metadata Documents (CIMD) are a SHOULD. Dynamic Client Registration (RFC 7591) is a MAY and **deprecated as of 2026-07-28**.
  - Sources: https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization/client-registration.md and https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization/authorization-server-discovery.md.
- **Claude** (https://claude.com/docs/connectors/building/authentication.md and https://claude.com/docs/connectors/custom/add-unlisted.md, undated pages):
  - Supported auth types: `oauth_dcr`, `oauth_cimd`, and **`static_headers`** ("Custom connectors on Free, Pro, Max, Ultra, Team, and Enterprise plans").
  - For an `Authorization` header the user types the whole value, including `Bearer `.
  - On Team and Enterprise plans an Owner enters the header once for the whole organization, so every member uses the same credential.
  - The server must be reachable from the public internet on port 443. Anthropic's egress range is `160.79.104.0/21`.
  - OAuth via Claude's own client needs: S256 PKCE; `"client_id_metadata_document_supported": true` **and** `"none"` in `token_endpoint_auth_methods_supported`, otherwise Claude falls back to DCR; the redirect URIs `https://claude.ai/api/mcp/auth_callback` and port-agnostic loopback; `resource` equal to the MCP URL; Claude uses only the first entry in `authorization_servers`; a 10 s endpoint timeout; rotated refresh tokens for public clients.
- **The C# MCP SDK** has `AddMcp(...)` / `McpAuthenticationOptions.ResourceMetadata` (`ProtectedResourceMetadata`) in `ModelContextProtocol.AspNetCore.Authentication`, per https://csharp.sdk.modelcontextprotocol.io/api/ModelContextProtocol.AspNetCore.Authentication.McpAuthenticationOptions.html. It covers the resource-server side only. **UNVERIFIED that 2.4.1 ships it.**
- **OpenIddict.AspNetCore 7.10.1** (2026-12-03) targets net11.0 (https://www.nuget.org/packages/OpenIddict.AspNetCore). Built-in CIMD or DCR support is **UNVERIFIED**; nothing found suggests either exists.
- **Not verified:** whether claude.ai works with JNotes's stateless transport (a `GET /mcp` returns 405) and protocol negotiation in practice. Only a real connection can show it.

## Steps

**Delivery.** All four PRs are small. `feature/mcp-follow-ups` was cut from `main` at cc7e61b.
1. Commit this plan on `feature/mcp-follow-ups` and use that branch for PR 1.
2. After each merge, cut the next branch from `main` (`feature/mcp-follow-ups-2-agents-overflow`, `-3-version`, `-4-claude-connector`).
3. PRs 1-3 are independent. PR 4 goes after PR 2, so its new copy row is covered by PR 2's overflow test.
4. Phase 5 (OAuth) is not started without an explicit decision from the user.

| PR | Content |
|---|---|
| 1 | Password-attempt limits (login, change password, create token) |
| 2 | `/account/agents` no horizontal overflow at 390px |
| 3 | Product version in the MCP `serverInfo` |
| 4 | claude.ai custom connector via request header (docs + page hint) |
| 5 (gated) | OAuth 2.1 for MCP: not recommended; spike first if wanted |

### PR 1: Password-attempt limits

**Decisions:**
- **Count failed attempts only, and reserve before verifying.** Each attempt takes a slot *before* the hash check, so N concurrent requests can't all slip past. A success clears the account's counter and gives the client's slot back.
- **Account limit, always on:** 10 failures in a 15-minute window, then refused until the window ends.
  - The key is the account's canonical name: the stored `Username` when the typed name resolves to an account (so case and collation variants share one counter), otherwise the trimmed, `ToLowerInvariant()` typed name.
  - Unknown names are counted and refused exactly like real ones. (Alternative spellings the collation accepts share a real account's counter but not an unknown name's, so a determined caller can still tell them apart, as timing already allows. Accepted.)
  - One counter is shared by `/login`, the change-password check and token creation: an oracle is an oracle.
  - While an account is refused, the password is not checked at all, so even the correct one gets the refusal.
- **Client-address limit, `/login` only:** 50 failures in 15 minutes per address. IPv4 addresses are used as-is (IPv4-mapped IPv6 is unmapped first); IPv6 addresses are cut to their /64.
  - **It is applied only to public addresses.** Loopback, RFC 1918, 100.64/10, link-local, ULA (`fc00::/7`) and `fe80::/10` are skipped.
  - Why: behind a reverse proxy without forwarded headers, every request comes from the proxy's private address. A per-address limit there would really be one global counter that a single attacker could use to lock everyone out.
  - With `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, the real (public) client address is what the limit sees.
  - The check is fail-safe for availability: the account limit always applies regardless.
  - It also skips the UI tests (127.0.0.1) and ApiTests (null address) for free.
- **Bounded memory, and a flood of made-up usernames never blocks a real account:**
  - Names that resolve to an account have their own table. It is never refused for capacity: it holds at most one entry per user.
  - Names that don't resolve go in a second table of at most 50,000. When it is full, the oldest entry is evicted (nothing is refused). A Warning is logged at most once a minute.
  - At most 50,000 tracked addresses. When that table is full, the address check is skipped for untracked addresses (fail open; the account limit still holds).
  - Account keys longer than 256 characters are hashed, so each entry is small.
  - Each table is a dictionary plus a list in window-start order, which is expiry order: expired entries are purged and the oldest evicted from the front, with no scan.
  - A single `lock` is enough at sign-in volumes.
- **A hand-written fixed window with `TimeProvider`, not `System.Threading.RateLimiting`.** The limit needs "check without spending", "refund on success" and a movable clock in Core tests. A token-bucket `PartitionedRateLimiter` also creates a partition on every check.
- **The logic lives in Core** (`JNotes.Core.Users`). Core's `AccountService` and `ApiTokenService` must enforce it whatever the caller does. Web passes only an `IPAddress?`.
- **State is in memory, per process.** A restart clears it, which is acceptable for a single-instance app. No environment variables: the numbers live in `PasswordAttemptLimitOptions`, overridable by test hosts, like `McpRateLimitOptions`.
- **What callers see:**
  - `/login` answers **429** with `Retry-After` (whole seconds) and the message "Too many failed sign-in attempts. Try again in N minutes." The message is the same whichever limit refused.
  - `/api` answers 429 with `code: "too_many_attempts"` and `Retry-After`.
  - Ordinary wrong passwords keep today's 200 and "Invalid username or password."
- **Not limited:** OIDC (there is no password to guess) and `/setup`, which only works before the first admin exists and verifies nothing.
- **Admin reset** clears the target account's counter, so the admin is a recovery path for a locked-out user.

**Steps:**
1. **Contracts.**
   - Add `src/JNotes.Contracts/Users/TooManyAttemptsException.cs` with:
     - `TooManyAttemptsException(TimeSpan retryAfter)`, whose message is built from the delay rounded **up** to whole minutes. Use "Try again in a minute." when the delay is 1 minute or less.
     - `TooManyAttemptsException(string message)`, for the client.
     - A `TimeSpan? RetryAfter` property.
   - In `ApiErrorCodes.cs` add `public const string TooManyAttempts = "too_many_attempts";`.
2. **Core options.** Add `src/JNotes.Core/Users/PasswordAttemptLimitOptions.cs` with `AccountMaxFailures = 10`, `AccountWindow = 15 min`, `ClientMaxFailures = 50`, `ClientWindow = 15 min`, `MaxTrackedUnknownNames = 50_000`, `MaxTrackedClients = 50_000`.
3. **Core address helper.** Add `src/JNotes.Core/Users/ClientAddressKey.cs`: pure static `string? For(IPAddress? address)`. It returns null for null and non-public addresses, as listed in the decisions.
4. **Core limiter.** Add `src/JNotes.Core/Users/PasswordAttemptLimiter.cs`, a singleton taking `IOptions<PasswordAttemptLimitOptions>`, `TimeProvider` and `ILogger<PasswordAttemptLimiter>`.
   - API: `bool TryBegin(string accountKey, string? accountName, string? clientKey, out TimeSpan retryAfter, out ClientSlot? clientSlot)` (`accountName` is the stored username, null for an unknown name: it picks the table and what is logged), `void Succeeded(string accountKey, ClientSlot? clientSlot)` (a success refunds only the window the attempt was counted in), `void Reset(string accountKey)`.
   - The window starts at the first counted attempt. `TryBegin` refuses when either counter is at its maximum within its window; otherwise it increments both.
   - Log one Warning per account per window, at the first refusal (the last allowed attempt may still succeed): "Password attempts are being throttled for {Account} after {Failures} failures." `{Account}` is the stored username when the account exists, otherwise the literal "an unknown username", so text typed into the wrong field is never logged. Never log passwords.
5. **Core verifier.**
   - Add `src/JNotes.Core/Users/IPasswordVerifier.cs` with `Task<UserAccount?> VerifyAsync(string username, string password, IPAddress? clientAddress, CancellationToken cancellationToken = default)`. It throws `TooManyAttemptsException` when refused and returns null for a wrong password, unknown user or passwordless account.
   - Add `PasswordVerifier.cs` (scoped). It does `GetUserByUsernameAsync(username)`, takes the canonical key, calls `limiter.TryBegin` (throws if refused), then `IUserRepository.VerifyPasswordAsync(canonicalOrTyped, password)` (kept as the single place that hashes), then `Succeeded` on success.
   - Register both in `AddJNotesCore` next to `IAccountService` (line ~158): `services.AddOptions<PasswordAttemptLimitOptions>(); services.AddSingleton<PasswordAttemptLimiter>(); services.AddScoped<IPasswordVerifier, PasswordVerifier>();`.
6. **Core callers.**
   - `AccountService.cs:67` and `ApiTokenService.cs:57`: inject `IPasswordVerifier` and replace `userRepository.VerifyPasswordAsync(user.Username, currentPassword ?? "", ct)` with `passwordVerifier.VerifyAsync(user.Username, currentPassword ?? "", null, ct)`. The behaviour is otherwise unchanged: `TooManyAttemptsException` propagates.
   - `UserManagementService.ResetPasswordAsync`: after `SetPasswordAsync`, load the target (`GetUserByIdAsync(targetUserId)`) and call `limiter.Reset(target.Username.ToLowerInvariant())`. Read the file first to fit its field style.
   - Add one line to the `IUserRepository.VerifyPasswordAsync` doc comment: password checks from callers go through `IPasswordVerifier`.
7. **Web login** (`Login.razor`): inject `IPasswordVerifier` instead of calling `UserRepository.VerifyPasswordAsync`. Pass `HttpContext.Connection.RemoteIpAddress`. On `TooManyAttemptsException ex`:
   - set `_loginError = ex.Message`;
   - set `HttpContext.Response.StatusCode = 429`;
   - set `HttpContext.Response.Headers.RetryAfter` to the seconds, rounded up, minimum 1;
   - return.

   Keep the `IUserRepository` inject only if something else on the page still uses it.
8. **Web API.**
   - `ApiErrorMapper`: add `TooManyAttemptsException => (StatusCodes.Status429TooManyRequests, ApiErrorCodes.TooManyAttempts)`.
   - `ApiExceptionFilter`: in the mapped branch, when `ex is TooManyAttemptsException { RetryAfter: { } delay }`, set `http.Response.Headers.RetryAfter`. Reword the class comment: it sets no caching headers, only `Retry-After` for this one case.
9. **Client.**
   - `JNotesApiClient.ToException`: add `ApiErrorCodes.TooManyAttempts => new TooManyAttemptsException(detail ?? "Too many attempts. Try again later.")`.
   - `ChangePassword.razor`: add `catch (TooManyAttemptsException ex) { _error = ex.Message; }`.
   - `AgentAccess.razor`: add the same catch before the generic one.
10. **Docs.**
    - `docs/authentication.md:48-49`: replace the "no rate limiting" lines with the rules (numbers, shared counter, 429, public-address-only client limit, proxy advice: set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` and don't also publish the app port directly, because `X-Forwarded-For` can then be spoofed; that bypasses only the address limit, not the account limit). Also state the lockout trade-off and that admin reset clears it.
    - `docs/configuration.md`: add a row for `ASPNETCORE_FORWARDEDHEADERS_ENABLED` (OIDC redirect URIs plus the client address used by the sign-in limit).
    - `docs/mcp.md` "Creating a token": wrong passwords count toward the same limit.
    - `CLAUDE.md:285`: replace the "Rate limiting: none" bullet. In "Authentication and users", add a bullet on `IPasswordVerifier`/`PasswordAttemptLimiter`: every password check goes through it; the reasons for in-memory state, the public-address rule and fail-closed/fail-open. Add the new tests to "Tests".
11. `dotnet format JNotes.slnx`, build, then run Tests, ApiTests and UiTests.

### PR 2: Connected agents page fits a 390px screen

1. **Measure first.** Add the UI test below *before* changing CSS. Run it with `JNOTES_UI_HEADED=1` if useful, and record which element overflows.
   - Assert `document.documentElement.scrollWidth <= document.documentElement.clientWidth`.
   - Assert the same for `document.querySelector('main.jn-page')` (`scrollWidth <= clientWidth`).
   - On failure, have the test print the offenders with:
     ```js
     () => { const vw = document.documentElement.clientWidth; return [...document.querySelectorAll('body *')].filter(e => { const r = e.getBoundingClientRect(); return r.width > 0 && r.right > vw + 0.5; }).map(e => `${e.tagName.toLowerCase()}${e.id ? '#' + e.id : ''}.${[...e.classList].join('.')} right=${Math.round(e.getBoundingClientRect().right)} inScroll=${!!e.closest('.jn-table-scroll')}`); }
     ```
   - Elements inside `.jn-table-scroll` may extend past the viewport by design: that table scrolls sideways. Only page-level growth is a bug.
   - Also open `/account` at 390px. If it overflows by the same amount, the cause is shared (`settings.css`/shell), so fix it there and add `/account` to the test.
2. **Likely cause, and the fix to apply if the measurement confirms it:** the absolutely positioned `.jn-visually-hidden` span in the last `<th>` (and the caption) escapes the non-positioned `.jn-table-scroll`, so the page's scroll width grows by about the Actions column's offset. The fix is `.jn-table-scroll { position: relative; }` in `src/JNotes.Web/wwwroot/css/settings.css:78-80` (this also helps the Settings table).
3. Fixes for the other candidates, to apply only if the measurement points at them:
   - `.jn-copy-row { flex-wrap: wrap; }` in `agents.css`, so the Copy button drops below the code.
   - A class on the token-name `<td>` (`AgentAccess.razor:86`, e.g. `class="jn-token-name"`) with `overflow-wrap: anywhere; min-width: 8rem;` in `agents.css`, so a 100-character name doesn't widen the table more than needed.
4. Don't restructure the page; keep the table (it scrolls sideways by design).
5. CI runs because `src/` changes.

### PR 3: MCP server version

**Decisions:**
- The product version is the GitHub Release tag. No new release process.
- Local and CI builds report `0.0.0-dev`; the Docker image built by the release workflow reports `X.Y.Z`.
- Report `AssemblyInformationalVersion` with any SDK-added `+<commit>` suffix stripped, so the version equals the tag.
- The name stays `jnotes`.

**Steps:**
1. `Directory.Build.props`: add `<Version>0.0.0-dev</Version>` (a default that `-p:Version=` overrides).
2. Add `src/JNotes.Web/Hosting/AppVersion.cs`, an internal static class:
   - `Current` reads `typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion`;
   - it cuts at the first `+`;
   - it falls back to `"0.0.0-dev"`.
3. `Program.cs:124`: change to `options.ServerInfo = new() { Name = "jnotes", Version = AppVersion.Current };`. If 2.4.1's `Implementation` has a `Title` property (check the package, **UNVERIFIED**), set `Title = "JNotes"`; otherwise leave it.
4. `Dockerfile`: after `COPY src/ src/` (line 21, so the restore layer cache is untouched), add `ARG JNOTES_VERSION=0.0.0-dev` and change line 22 to `RUN dotnet publish src/JNotes.Web/JNotes.Web.csproj -c Release -o /app/publish -p:Version=${JNOTES_VERSION}`.
5. `.github/workflows/docker-publish.yml`: add `build-args: JNOTES_VERSION=${{ steps.version.outputs.version }}` to **both** `docker/build-push-action` steps (lines 80-90 and 112-121). They must be identical so the push step stays a cache hit.
6. Docs:
   - `docs/development.md` "Continuous integration": the image's app version is the release tag, and local builds report `0.0.0-dev`.
   - `docs/mcp.md`: a short note that `serverInfo.version` is the JNotes release.

### PR 4: claude.ai custom connector with a request header (no OAuth)

1. **The user verifies first** (see Manual verification 4) on an HTTPS, internet-reachable instance. If it doesn't work, stop and report what failed (401, 405, or protocol negotiation); don't build anything else.
2. `docs/mcp.md`:
   - Replace the "Not supported: OAuth…" bullet (line 62) with a **claude.ai / Claude Desktop / mobile** section:
     - Customize → Connectors → Add custom connector;
     - URL `https://<host>/mcp`;
     - sign-in "No sign-in" or "API key", whichever the dialog offers;
     - request header `Authorization` with the value `Bearer jnt_…` (type the `Bearer ` prefix yourself unless the dialog's "Send as: Authorization: Bearer" adds it).
   - Requirements: public HTTPS on port 443, reachable from Anthropic's `160.79.104.0/21`.
   - **Warning:** on Team and Enterprise plans an Owner enters the header once and every member then acts as that one JNotes user. Use it only for a personal plan or a deliberately shared account.
   - Recommend a read-only token, and link `docs/authentication.md` (exposing JNotes to the internet makes PR 1's limits matter).
   - Say that Claude's request headers can't be edited after the connector is added ("You can't change authentication settings after you add a connector"), so replacing an expired or revoked token means removing the connector and adding it again. Tokens expire after 90 days by default.
   - Keep "OAuth sign-in and dynamic client registration aren't supported".
3. `AgentAccess.razor` alert (lines 45-52): add one paragraph, "To add it in claude.ai, use this URL and an `Authorization` request header with this value:", followed by a third `.jn-copy-row` with `<code id="new-token-header" class="jn-code jn-secret">Bearer @_created.Secret</code>` and a "Copy header value" button (`data-copy-target="new-token-header"`). Keep the text short.
4. Extend PR 2's overflow test, and `AgentAccessTests.A_token_is_created_shown_once…`, to cover the new row (text `Bearer jnt_…`; the secret still never reaches storage or the URL).
5. `CLAUDE.md` "Agent access (MCP)": the page's third snippet; claude.ai works with the token as a request header; OAuth is deliberately absent (see Phase 5).

### Phase 5 (gated): OAuth 2.1 for `/mcp`. Recommendation: don't build it now

**Why not:**
- PR 4 already serves the claude.ai use case for personal plans with the existing tokens. OAuth would add value only for Team/Enterprise per-member identity, or for sparing the user a copy and paste.
- Building it turns JNotes into an OAuth authorization server: authorization codes, PKCE, refresh-token rotation, a consent page, discovery metadata, and either CIMD (the server fetches a client-supplied URL, which **reintroduces the SSRF surface the MCP plan deliberately avoided**; it would need a host allowlist) or deprecated DCR (unbounded client registrations, needing their own table, cleanup and limit).
- It also needs new tables and a migration, signing keys, and new tests. Roughly 3-4 PRs, all security-critical.

**Options, if the user later wants it:**
- **(A) In-process with OpenIddict 7.10.1** (targets net11.0):
  - Its EF Core stores would be registered in Core's `AddJNotesCore` against `JNotesDbContext` (Web is banned from `DbContext`), and its server/validation handlers and a static-SSR consent page would live in Web. This fits the "interface in Core, hosting in Web" rule.
  - CIMD and DCR would most likely need custom handlers (**UNVERIFIED**).
  - Protected Resource Metadata would come from the SDK's `AddMcp` handler, if 2.4.1 has it (**UNVERIFIED**).
  - Each grant should appear and be revocable on Connected agents.
- **(B) Delegate to `OIDC_AUTHORITY`:**
  - JNotes becomes only a resource server: it serves Protected Resource Metadata naming the IdP and validates IdP-issued JWTs (audience = the MCP URL) mapped to `OidcSubject`.
  - Cheapest in JNotes, but every operator's IdP must support CIMD or DCR, RFC 8707 audiences, public clients and Claude's redirect URIs, and be internet-reachable. Authentik's support is **UNVERIFIED**.
  - Works only for OIDC-linked accounts, and revocation lives in the IdP.
- **(C) Don't build it (recommended).**

If (A) is chosen, start with a one-PR spike: OpenIddict on net11, code flow with PKCE, a CIMD handler limited to `claude.ai` hosts, tested against a real claude.ai custom connector. Plan the rest in detail only after that.

## Tests to add or update

**PR 1**

*`tests/JNotes.Tests/Users/PasswordAttemptLimiterTests.cs`* (unit; build the limiter directly with `TestTimeProvider` and small options):
- 10 failures refuse the 11th, with a `retryAfter` equal to the rest of the window; the window expiring allows attempts again.
- A success clears the account counter and gives the client slot back.
- Two accounts are independent.
- The client limit refuses across different accounts.
- A null client key skips the client limit.
- The unknown-name cap: a flood past it leaves an existing account able to sign in and still limited at 10, and a throttled one stays throttled; the table never exceeds its cap; the oldest entry is evicted; expired entries make room first.
- The client cap: when full, a new client is skipped.
- Concurrency: 50 parallel `TryBegin` calls on one key never grant more than the maximum.

*`tests/JNotes.Tests/Users/ClientAddressKeyTests.cs`* (unit): loopback, RFC 1918, CGNAT, link-local, ULA (also when IPv4-mapped) → null; a public IPv4 is itself, mapped or not; two IPv6 addresses in one /64 give the same key.

*Core integration* (`AccountServiceTests`, `ApiTokenServiceTests`):
- After 10 wrong current passwords, `TooManyAttemptsException` is thrown even for the correct one.
- The counter is shared between `ChangeMyPasswordAsync` and token creation.
- Moving `Clock` past the window allows attempts again.
- An admin `ResetPasswordAsync` clears it (`UserManagementServiceTests`).
- Use users created per test (`CreateUserAsync`), not A/B, so other tests keep their budget.

*`tests/JNotes.ApiTests/SignInThrottleApiTests.cs`* (throwaway users; factor a `PostLoginFormAsync` returning the raw response out of `ApiTestClient.LoginAsync`):
- Ten wrong passwords on `/login` return 200 with "Invalid username or password."
- The 11th, with the **correct** password, returns 429, a `Retry-After` of at least 1, and an HTML body with the throttle message. It must not be the `/not-found` page.
- A different user still signs in.
- A mixed-case username counts toward the same account.
- An unknown username is throttled identically.
- With a signed-in client, `POST /api/account/password` and `POST /api/account/tokens` return 429 with `too_many_attempts` and `Retry-After` once the account is throttled.
- `ApiErrorMapperTests` gains the new row.
- `ClientContractTests`: `HttpAccountService.ChangeMyPasswordAsync` throws `TooManyAttemptsException`.
- The existing route-enumeration and antiforgery tests stay green.

*UiTests* (`SmokeTests` or a new `SignInThrottleTests`, throwaway user): ten wrong passwords through the real form, then the correct one shows "Too many failed sign-in attempts". `s.Allow(@"http 429: POST .*/login")` and the matching `console.error … status of 429` line. Existing UI tests must pass unchanged (loopback skips the client limit; every user stays under 10 failures).

**PR 2**

UiTests `AgentAccessTests.The_page_does_not_overflow_sideways_on_a_phone`:
- Viewport 390×844, a throwaway `carol` user.
- Create one token with a 100-character name of one unbroken word (the input's `maxlength`) and keep its alert open.
- Assert no page-level horizontal overflow, as in Step 1 of PR 2, both with the alert open and after Dismiss.
- Then also with the OIDC "Sign in again" state, using a stale-cookie user as in the existing test.

**PR 3**

`McpEndpointTests`: `initialize` returns `serverInfo.name == "jnotes"`, and `serverInfo.version` equals the Web assembly's informational version with `+…` cut, does not contain `+`, and is not `1.0.0.0` (it is `0.0.0-dev` in test builds). Add a unit test for the `AppVersion` stripping if it is factored as `AppVersion.Normalize(string?)`.

**PR 4**

The UI assertions in PR 4, Step 4. No automated claude.ai test is possible.

## Manual verification (for the tester)

Use a throwaway database and folder only:
```bash
POSTGRES_HOST=localhost POSTGRES_DB=jnotes_manual_<x> POSTGRES_USER=jnotes POSTGRES_PASSWORD=jnotes NOTES_PATH="$(mktemp -d)/notes" MCP_ENABLED=true dotnet run --project src/JNotes.Web --no-launch-profile --urls http://localhost:5199
```
Create the database first with `createdb` against `jnotes-debug-db`, and drop it afterwards. Never use `jnotes`, and never stop or recreate the debug containers.

Run every time: `dotnet build JNotes.slnx`, `dotnet test JNotes.slnx`, `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests`, `dotnet format JNotes.slnx --verify-no-changes`.

1. **PR 1.** Complete `/setup`, create a member `mallory`, then sign out.
   - Ten wrong passwords for `mallory`: each shows "Invalid username or password."
   - The 11th, with the right password: "Too many failed sign-in attempts. Try again in 15 minutes." Check `curl -i` or devtools for a 429 status and a `Retry-After` header.
   - The admin can still sign in. As admin, reset mallory's password in Administration; mallory can now sign in at once.
   - Signed in as admin, enter a wrong current password on My account → Change password 10 times: the next attempt shows the throttle message, inline, with no error banner.
   - The same on Connected agents → Create token.
   - The server log shows one Warning per throttled account and never a password.
2. **PR 2.** Chromium devtools, device toolbar at 390×844, `/account/agents`: create a token with a long one-word name and leave the alert open.
   - In the console, `document.documentElement.scrollWidth === document.documentElement.clientWidth` and the same for `main.jn-page` must both be true.
   - The token table scrolls sideways inside its own box; the page doesn't.
   - Check both themes and `/settings` (the user table) for regressions.
3. **PR 3.** `curl -s -X POST http://localhost:5199/mcp -H "Authorization: Bearer <token>" -H "Accept: application/json, text/event-stream" -H "Content-Type: application/json" -d '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}'` shows `"serverInfo":{"name":"jnotes","version":"0.0.0-dev"…}`.
   - `docker build --build-arg JNOTES_VERSION=9.9.9 -t jnotes:vercheck .`, run it against a throwaway database, and the same call shows `9.9.9`. Remove the `jnotes:vercheck` image afterwards.
   - The release workflow itself is verified only on the next real release; check `serverInfo.version` there.
4. **PR 4 (the user, with a claude.ai account and a public HTTPS instance; the tester can't do this):**
   - Create a read-only token, then in claude.ai: Customize → Connectors → Add custom connector, URL `https://<host>/mcp`, request header `Authorization` = `Bearer jnt_…`.
   - Ask "list my JNotes tags" and "search my notes for X": the tools are listed and answer.
   - Revoke the token: the connector fails with an authorization error.
   - Record the dialog's exact option names in `docs/mcp.md`.

## Risks and edge cases

- **Account lockout as denial of service.** Anyone who knows a username can keep that account's password sign-in blocked by sending 10 guesses every 15 minutes. This is accepted and documented. Mitigations: OIDC still works, existing sessions stay signed in, the block expires after the window, and an admin reset clears it. The alternative of keying on account plus address doesn't help behind a proxy. **The admin reset doesn't help the only admin** (it refuses your own account, and a locked-out admin can't sign in to use it): on a single-admin, password-only instance the ways out are to stop the guessing and wait, or restart the app. `docs/authentication.md` must say so.
- **Spoofed `X-Forwarded-For`.** With `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` and the container port also published directly, a spoofed header can bypass the address limit and mint address keys (bounded by the fail-open cap). It never bypasses the account limit.
- **Docker networking can hide the real address.** Docker's userland proxy, or a tunnel such as cloudflared, makes every client look private, so the address limit is silently off. Documented; the account limit still holds.
- **Username enumeration by timing already exists** (an unknown user isn't hashed). The limiter doesn't add a new signal: unknown names are counted the same way, and the message is the same whichever limit refused.
- **Static SSR and the 429.** If the status-code-pages middleware does replace the 429 page despite the content type, the ApiTests body assertion catches it. The fallback is to set `context.Features.Get<IStatusCodePagesFeature>()!.Enabled = false` in the handler.
- **Shared test users.** Shared users (`admin`, `alice`, `bob`) accumulate wrong-password failures across a run. They stay under 10 today. If a future test pushes one over, move that test to a throwaway user rather than raising the limit in the fixture.
- **In-memory counters reset on restart.** An attacker gets a fresh budget after a restart. Acceptable.
- **Overflow measurement.** The 390px figure came from one tester session. If the new test passes before any CSS change, run the off-state and OIDC states and `/account` before concluding; don't ship speculative CSS.
- **Version.** SourceLink may append `+<sha>` locally; it is stripped. A workflow run started by hand builds `0.0.0-dev` (the version step runs only for releases), which is correct. Forks build `0.0.0-dev`.
- **claude.ai specifics are unverified.** Claude's support for the stateless transport (`GET /mcp` returns 405) and for the protocol revision SDK 2.4.1 negotiates is unverified until PR 4's manual check. Team/Enterprise organizations share one credential, which the docs must state plainly. Exposing `/mcp` publicly also exposes `/login`, so PR 1 should merge first.
- **OAuth (if ever built).** CIMD makes JNotes fetch client-supplied URLs (SSRF), and DCR grows a client table without bound. The latest spec deprecates DCR.

## Open questions

Each has a recommended default; the defaults apply unless you say otherwise.

1. **Limit numbers.** Default: 10 failures per account and 50 per public client address, each in 15 minutes. These are constants in options, with no environment variable.
2. **Address limit scope.** Default: public addresses only. Alternatives: every address (risks a global lockout behind a proxy without forwarded headers), or none.
3. **One counter for login, password change and token creation.** Default: shared.
4. **A throttled `/login` answers 429.** Default: yes, with `Retry-After`. The alternative is 200 with the message, like a wrong password.
5. **Hash a dummy password for unknown usernames to remove the timing leak.** Default: not in this change; noted as a follow-up.
6. **Version string.** Default: the release tag, `0.0.0-dev` otherwise, `+sha` stripped. Alternative: keep `+sha` for debugging.
7. **PR 4 (claude.ai through a request header).** Default: do it after your manual check, with the Team/Enterprise warning.
8. **OAuth.** Default: don't build it. If you want it, approve a spike PR for option (A) first.

## Out of scope

- Implementing OAuth, Protected Resource Metadata, CIMD or DCR (Phase 5 stays a decision, not work).
- CAPTCHAs, persistent or database-backed lockouts, an admin screen for lockouts, and rate limits on other endpoints (`/api` in general, `/setup`, `/login/oidc`).
- Changing the MCP per-token limits, adding `UseForwardedHeaders`/`KnownProxies` configuration of our own, or IP allowlists.
- Restructuring the Connected agents page or the Settings table beyond the measured CSS fix.
- Inventing a release process (changelogs, version bumps in code, tagging automation).
- **Never:** edit `InitialCreate`, run `dotnet ef database update` against `jnotes`, or stop, remove or recreate the `jnotes-debug-*` containers. PR 1 adds no migration (all its state is in memory).
