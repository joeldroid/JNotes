using System.Net;
using System.Net.Http.Json;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;
using JNotes.Core.Agents;
using JNotes.Core.Data;
using JNotes.Core.Users;
using JNotes.Tests.Infrastructure;
using JNotes.Web.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.ApiTests;

/// <summary>
/// <c>/api/account/tokens</c> (cookie-authenticated, antiforgery-protected) and the <c>JNotesBearer</c> scheme the future
/// MCP endpoint will use. No <c>/mcp</c> route exists yet and tests may not add endpoints, so the bearer handler is
/// exercised through <c>AuthenticateAsync("JNotesBearer")</c> on a hand-built <see cref="DefaultHttpContext"/>.
/// </summary>
[Collection(ApiCollection.Name)]
public class AgentTokenApiTests(ApiAppFixture app)
{
    private static CreateApiTokenRequest Request(string name, string? password, ApiTokenScope scope = ApiTokenScope.Read, int? days = 90) =>
        new(name, scope, days, password);

    private static async Task<CreatedApiToken> CreateAsync(ApiTestClient client, string name = "agent", ApiTokenScope scope = ApiTokenScope.Read, int? days = 90)
    {
        var response = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request(name, client.User.Password, scope, days));
        return await ApiTestClient.ReadAsync<CreatedApiToken>(response);
    }

    private static async Task<IReadOnlyList<ApiTokenInfo>> ListAsync(ApiTestClient client) =>
        await ApiTestClient.ReadAsync<IReadOnlyList<ApiTokenInfo>>(await client.GetAsync("/api/account/tokens"));

    private static HttpContext BearerContext(IServiceScope scope, string? authorization)
    {
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        if (authorization is not null)
        {
            context.Request.Headers.Authorization = authorization;
        }

        return context;
    }

    // ---- /api/session ----

    [Fact]
    public async Task The_session_reports_McpEnabled_for_anonymous_and_signed_in_callers()
    {
        using var anonymous = app.CreateClient();
        Assert.True((await ApiTestClient.ReadAsync<SessionInfo>(await anonymous.GetAsync("/api/session"))).McpEnabled);

        var client = await ApiTestClient.SignInAsync(app, app.Alice);
        Assert.True((await ApiTestClient.ReadAsync<SessionInfo>(await client.GetAsync("/api/session"))).McpEnabled);
    }

    // ---- the three endpoints ----

    [Fact]
    public async Task The_token_endpoints_answer_401_without_a_cookie_and_never_redirect()
    {
        using var http = app.CreateClient();

        var list = await http.GetAsync("/api/account/tokens");
        var create = await http.PostAsJsonAsync("/api/account/tokens", Request("x", "pw"), JNotesJsonContext.Default.Options);
        var revoke = await http.DeleteAsync($"/api/account/tokens/{Guid.NewGuid()}");

        foreach (var response in new[] { list, create, revoke })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Null(response.Headers.Location);
        }
    }

    [Fact]
    public async Task Create_and_revoke_need_the_antiforgery_header()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);

        var create = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request("x", user.Password), csrf: false);
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Antiforgery, create);

        var created = await CreateAsync(client);
        var revoke = await client.SendAsync(HttpMethod.Delete, $"/api/account/tokens/{created.Token.Id}", csrf: false);
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Antiforgery, revoke);
        Assert.Single(await ListAsync(client)); // the refused DELETE removed nothing
    }

    [Fact]
    public async Task Creating_returns_the_secret_once_and_the_list_never_shows_it_or_its_hash()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);

        var response = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request("Claude Code", user.Password, ApiTokenScope.ReadWrite, 30));
        var created = await ApiTestClient.ReadAsync<CreatedApiToken>(response);

        Assert.True(ApiTokenSecret.LooksLikeSecret(created.Secret));
        Assert.Equal("Claude Code", created.Token.Name);
        Assert.Equal(ApiTokenScope.ReadWrite, created.Token.Scope);
        Assert.NotNull(created.Token.ExpiresAt);

        var listText = await (await client.GetAsync("/api/account/tokens")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(created.Secret, listText);
        Assert.DoesNotContain(ApiTokenSecret.Hash(created.Secret), listText);
        Assert.DoesNotContain("secret", listText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hash", listText, StringComparison.OrdinalIgnoreCase);

        var listed = Assert.Single(await ListAsync(client));
        Assert.Equal(created.Token, listed);
        Assert.Contains("\"scope\":\"ReadWrite\"", listText);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Creating_with_the_wrong_or_no_password_is_400_incorrect_password_and_creates_nothing()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);

        var wrong = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request("x", "not-the-password"));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.IncorrectPassword, wrong);
        var missing = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request("x", null));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.IncorrectPassword, missing);

        Assert.Empty(await ListAsync(client));
    }

    [Fact]
    public async Task Rule_violations_are_400_validation_with_a_message()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);

        var blank = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request("  ", user.Password));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Validation, blank);
        var tooLong = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request(new string('n', 101), user.Password));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Validation, tooLong);
        var badExpiry = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request("x", user.Password, days: 0));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Validation, badExpiry);
        var badScope = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request("x", user.Password, (ApiTokenScope)99));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Validation, badScope);
        Assert.Empty(await ListAsync(client));

        for (var i = 0; i < ApiTokenRules.MaxTokensPerUser; i++)
        {
            await CreateAsync(client, $"token {i}");
        }

        var eleventh = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request("one too many", user.Password));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Validation, eleventh);
        var problem = System.Text.Json.JsonSerializer.Deserialize(await eleventh.Content.ReadAsStringAsync(), JNotesJsonContext.Default.ApiProblem)!;
        Assert.Contains("at most 10", problem.Detail);
    }

    [Fact]
    public async Task A_user_cannot_list_or_revoke_another_users_token()
    {
        var alice = await ApiTestClient.SignInAsync(app, await app.CreateThrowawayUserAsync());
        var bob = await ApiTestClient.SignInAsync(app, await app.CreateThrowawayUserAsync());
        var alices = await CreateAsync(alice, "alice's");

        Assert.Empty(await ListAsync(bob));

        var response = await bob.SendAsync(HttpMethod.Delete, $"/api/account/tokens/{alices.Token.Id}");
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.NotFound, ApiErrorCodes.TokenNotFound, response);

        Assert.Single(await ListAsync(alice));
        await using var scope = app.Services.CreateAsyncScope();
        Assert.NotNull(await scope.ServiceProvider.GetRequiredService<IApiTokenAuthenticator>().AuthenticateAsync(alices.Secret));
    }

    [Fact]
    public async Task Revoking_deletes_the_token_and_it_stops_authenticating()
    {
        var client = await ApiTestClient.SignInAsync(app, await app.CreateThrowawayUserAsync());
        var created = await CreateAsync(client);

        var response = await client.SendAsync(HttpMethod.Delete, $"/api/account/tokens/{created.Token.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await ListAsync(client));
        await using var scope = app.Services.CreateAsyncScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IApiTokenAuthenticator>().AuthenticateAsync(created.Secret));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.NotFound,
            ApiErrorCodes.TokenNotFound,
            await client.SendAsync(HttpMethod.Delete, $"/api/account/tokens/{created.Token.Id}"));
    }

    [Fact]
    public async Task An_oidc_only_account_needs_a_recent_sign_in_to_create_a_token()
    {
        var user = await app.CreateOidcOnlyUserAsync();

        var (staleName, staleValue) = await TestAuthCookie.ForUserAsync(app.Services, user.Id, DateTimeOffset.UtcNow.AddHours(-1));
        var stale = await ApiTestClient.FromCookieAsync(app, user, staleName, staleValue);
        var refused = await stale.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request("stale", null));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.Forbidden, ApiErrorCodes.ReauthRequired, refused);
        Assert.Empty(await ListAsync(stale));

        var (freshName, freshValue) = await TestAuthCookie.ForUserAsync(app.Services, user.Id, DateTimeOffset.UtcNow);
        var fresh = await ApiTestClient.FromCookieAsync(app, user, freshName, freshValue);
        var created = await ApiTestClient.ReadAsync<CreatedApiToken>(await fresh.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", Request("fresh", null)));
        Assert.Equal("fresh", created.Token.Name);
    }

    // ---- a token never authenticates /api ----

    [Fact]
    public async Task A_bearer_token_does_not_authenticate_api_requests()
    {
        var client = await ApiTestClient.SignInAsync(app, await app.CreateThrowawayUserAsync());
        var created = await CreateAsync(client, scope: ApiTokenScope.ReadWrite);

        using var http = app.CreateClient(); // no cookie
        foreach (var url in new[] { "/api/account", "/api/notes", "/api/account/tokens" })
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + created.Secret);

            var response = await http.SendAsync(request);

            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"GET {url} answered {(int)response.StatusCode} to a bearer token.");
            Assert.Null(response.Headers.Location);
        }

        var write = new HttpRequestMessage(HttpMethod.Post, "/api/account/tokens") { Content = JsonContent.Create(Request("x", "pw"), options: JNotesJsonContext.Default.Options) };
        write.Headers.TryAddWithoutValidation("Authorization", "Bearer " + created.Secret);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(write)).StatusCode);

        // The anonymous session endpoint ignores it too.
        var sessionRequest = new HttpRequestMessage(HttpMethod.Get, "/api/session");
        sessionRequest.Headers.TryAddWithoutValidation("Authorization", "Bearer " + created.Secret);
        Assert.False((await ApiTestClient.ReadAsync<SessionInfo>(await http.SendAsync(sessionRequest))).IsAuthenticated);
    }

    [Fact]
    public async Task The_default_scheme_stays_the_cookie_and_JNotesBearer_is_not_the_default()
    {
        var schemes = app.Services.GetRequiredService<IAuthenticationSchemeProvider>();

        Assert.Equal(CookieAuthenticationDefaults.AuthenticationScheme, (await schemes.GetDefaultAuthenticateSchemeAsync())!.Name);
        Assert.Equal(CookieAuthenticationDefaults.AuthenticationScheme, (await schemes.GetDefaultChallengeSchemeAsync())!.Name);
        Assert.NotNull(await schemes.GetSchemeAsync(BearerTokenHandler.SchemeName));

        var client = await ApiTestClient.SignInAsync(app, await app.CreateThrowawayUserAsync());
        var created = await CreateAsync(client);
        await using var scope = app.Services.CreateAsyncScope();
        var context = BearerContext(scope, "Bearer " + created.Secret);

        // Without naming the scheme, the bearer header authenticates nobody.
        Assert.False((await context.AuthenticateAsync()).Succeeded);
    }

    // ---- the JNotesBearer handler ----

    [Fact]
    public async Task JNotesBearer_authenticates_a_valid_token_as_its_user_with_the_token_claims()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);
        var created = await CreateAsync(client, scope: ApiTokenScope.ReadWrite);
        await using var scope = app.Services.CreateAsyncScope();
        var context = BearerContext(scope, "Bearer " + created.Secret);

        var result = await context.AuthenticateAsync(BearerTokenHandler.SchemeName);

        Assert.True(result.Succeeded);
        var principal = result.Principal!;
        Assert.True(principal.Identity!.IsAuthenticated);
        Assert.Equal(user.Id.ToString(), principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        Assert.Equal(user.Username, principal.FindFirst(System.Security.Claims.ClaimTypes.Name)!.Value);
        Assert.Equal("Member", principal.FindFirst(System.Security.Claims.ClaimTypes.Role)!.Value);
        Assert.Equal(created.Token.Id.ToString(), principal.FindFirst(JNotesClaimTypes.TokenId)!.Value);
        Assert.Equal("ReadWrite", principal.FindFirst(JNotesClaimTypes.TokenScope)!.Value);
        Assert.NotNull(principal.FindFirst(JNotesClaimTypes.SecurityStamp));

        // A token is not a sign-in: it never counts as recent.
        Assert.False(RecentAuthentication.IsFresh(ClaimsPrincipalFactory.GetAuthenticatedAt(principal), DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task JNotesBearer_reports_the_live_role()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);
        var created = await CreateAsync(client);
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<JNotesDbContext>>().CreateDbContextAsync())
        {
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.Admin));
        }

        await using var scope = app.Services.CreateAsyncScope();
        var result = await BearerContext(scope, "Bearer " + created.Secret).AuthenticateAsync(BearerTokenHandler.SchemeName);

        Assert.Equal("Admin", result.Principal!.FindFirst(System.Security.Claims.ClaimTypes.Role)!.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Basic dXNlcjpwYXNz")]
    [InlineData("Bearer ")]
    [InlineData("Bearer not-a-token")]
    [InlineData("Bearer jnt_0123456789012345678901234567890123456789012")]
    public async Task JNotesBearer_does_not_authenticate_missing_or_unknown_credentials(string? header)
    {
        await using var scope = app.Services.CreateAsyncScope();

        var result = await BearerContext(scope, header).AuthenticateAsync(BearerTokenHandler.SchemeName);

        Assert.False(result.Succeeded);
        Assert.Null(result.Principal);
    }

    [Fact]
    public async Task JNotesBearer_does_not_authenticate_a_revoked_token_or_a_deleted_user()
    {
        var client = await ApiTestClient.SignInAsync(app, await app.CreateThrowawayUserAsync());
        var revoked = await CreateAsync(client);
        var doomed = await app.CreateThrowawayUserAsync();
        var doomedClient = await ApiTestClient.SignInAsync(app, doomed);
        var orphaned = await CreateAsync(doomedClient);
        await client.SendAsync(HttpMethod.Delete, $"/api/account/tokens/{revoked.Token.Id}");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserManagementService>().DeleteUserAsync(doomed.Id, app.Admin.Id);
        }

        await using var checkScope = app.Services.CreateAsyncScope();
        Assert.False((await BearerContext(checkScope, "Bearer " + revoked.Secret).AuthenticateAsync(BearerTokenHandler.SchemeName)).Succeeded);
        Assert.False((await BearerContext(checkScope, "Bearer " + orphaned.Secret).AuthenticateAsync(BearerTokenHandler.SchemeName)).Succeeded);
    }

    [Fact]
    public async Task JNotesBearer_challenge_is_401_with_WWW_Authenticate_Bearer_and_no_redirect()
    {
        await using var scope = app.Services.CreateAsyncScope();
        var context = BearerContext(scope, null);

        await context.ChallengeAsync(BearerTokenHandler.SchemeName);

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        Assert.Equal("Bearer", context.Response.Headers.WWWAuthenticate.ToString());
        Assert.False(context.Response.Headers.ContainsKey("Location"));
    }
}
