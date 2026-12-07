using JNotes.ApiTests.Infrastructure;
using JNotes.Client.Api;
using JNotes.Client.Auth;
using JNotes.Core.Agents;
using JNotes.Core.Users;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.ApiTests;

/// <summary>
/// The browser's <see cref="HttpApiTokenService"/> over the in-process server: the same calls the Connected agents page makes,
/// checking it behaves like Core's <c>ApiTokenService</c> (typed exceptions) and that a lost session reaches the handler.
/// </summary>
[Collection(ApiCollection.Name)]
public class HttpApiTokenServiceTests(ApiAppFixture app)
{
    private sealed class RecordingUnauthorizedHandler : IUnauthorizedHandler
    {
        public int Calls { get; private set; }

        public void OnUnauthorized() => Calls++;
    }

    private static async Task<(HttpApiTokenService Tokens, RecordingUnauthorizedHandler Unauthorized)> ServiceForAsync(ApiTestClient signedIn)
    {
        var session = new ClientSession(signedIn.Http);
        await session.LoadAsync();
        var unauthorized = new RecordingUnauthorizedHandler();
        return (new HttpApiTokenService(new JNotesApiClient(signedIn.Http, session, unauthorized)), unauthorized);
    }

    [Fact]
    public async Task Tokens_round_trip_through_the_http_service()
    {
        var user = await app.CreateThrowawayUserAsync();
        var (tokens, _) = await ServiceForAsync(await ApiTestClient.SignInAsync(app, user));

        var created = await tokens.CreateAsync("laptop", ApiTokenScope.ReadWrite, 30, user.Password);
        var listed = await tokens.ListAsync();

        Assert.True(ApiTokenSecret.LooksLikeSecret(created.Secret));
        Assert.Equal(created.Token, Assert.Single(listed));
        Assert.Equal(ApiTokenScope.ReadWrite, created.Token.Scope);
        Assert.NotNull(created.Token.ExpiresAt);

        Assert.True(await tokens.RevokeAsync(created.Token.Id));
        Assert.Empty(await tokens.ListAsync());
        Assert.False(await tokens.RevokeAsync(created.Token.Id));
    }

    [Fact]
    public async Task A_never_expiring_token_has_no_expiry()
    {
        var user = await app.CreateThrowawayUserAsync();
        var (tokens, _) = await ServiceForAsync(await ApiTestClient.SignInAsync(app, user));

        var created = await tokens.CreateAsync("forever", ApiTokenScope.Read, null, user.Password);

        Assert.Null(created.Token.ExpiresAt);
    }

    [Fact]
    public async Task A_wrong_password_is_an_IncorrectPasswordException()
    {
        var user = await app.CreateThrowawayUserAsync();
        var (tokens, _) = await ServiceForAsync(await ApiTestClient.SignInAsync(app, user));

        await Assert.ThrowsAsync<IncorrectPasswordException>(() => tokens.CreateAsync("x", ApiTokenScope.Read, 90, "nope"));

        Assert.Empty(await tokens.ListAsync());
    }

    [Fact]
    public async Task A_broken_rule_is_an_ApiTokenValidationException_with_the_servers_message()
    {
        var user = await app.CreateThrowawayUserAsync();
        var (tokens, _) = await ServiceForAsync(await ApiTestClient.SignInAsync(app, user));

        var blank = await Assert.ThrowsAsync<ApiTokenValidationException>(() => tokens.CreateAsync(" ", ApiTokenScope.Read, 90, user.Password));
        Assert.Equal("Give the token a name.", blank.Message);
        await Assert.ThrowsAsync<ApiTokenValidationException>(() => tokens.CreateAsync("x", ApiTokenScope.Read, 0, user.Password));
    }

    [Fact]
    public async Task Another_users_token_is_not_revoked_and_reads_as_false()
    {
        var alice = await app.CreateThrowawayUserAsync();
        var bob = await app.CreateThrowawayUserAsync();
        var (alices, _) = await ServiceForAsync(await ApiTestClient.SignInAsync(app, alice));
        var (bobs, _) = await ServiceForAsync(await ApiTestClient.SignInAsync(app, bob));
        var created = await alices.CreateAsync("alice's", ApiTokenScope.Read, 90, alice.Password);

        Assert.False(await bobs.RevokeAsync(created.Token.Id));
        Assert.Empty(await bobs.ListAsync());
        Assert.Single(await alices.ListAsync());
    }

    [Fact]
    public async Task An_oidc_only_account_without_a_recent_sign_in_gets_a_ReauthenticationRequiredException_with_the_servers_message()
    {
        var user = await app.CreateOidcOnlyUserAsync();
        var (name, value) = await Tests.Infrastructure.TestAuthCookie.ForUserAsync(app.Services, user.Id, DateTimeOffset.UtcNow.AddHours(-1));
        var (tokens, _) = await ServiceForAsync(await ApiTestClient.FromCookieAsync(app, user, name, value));

        var ex = await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => tokens.CreateAsync("x", ApiTokenScope.Read, 90, null));

        Assert.Equal("Sign in again to create an access token.", ex.Message);
    }

    [Fact]
    public async Task A_lost_session_invokes_the_unauthorized_handler_and_throws_ApiException()
    {
        var doomed = await app.CreateThrowawayUserAsync();
        var (tokens, unauthorized) = await ServiceForAsync(await ApiTestClient.SignInAsync(app, doomed));
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserManagementService>().DeleteUserAsync(doomed.Id, app.Admin.Id);
        }

        var list = await Assert.ThrowsAsync<ApiException>(() => tokens.ListAsync());
        Assert.True(list.IsUnauthorized);
        var create = await Assert.ThrowsAsync<ApiException>(() => tokens.CreateAsync("x", ApiTokenScope.Read, 90, doomed.Password));
        Assert.True(create.IsUnauthorized);
        var revoke = await Assert.ThrowsAsync<ApiException>(() => tokens.RevokeAsync(Guid.NewGuid()));
        Assert.True(revoke.IsUnauthorized);

        Assert.Equal(3, unauthorized.Calls);
    }
}
