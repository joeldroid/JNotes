using JNotes.Core.Agents;
using JNotes.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace JNotes.Tests.Integration;

public class ApiTokenAuthenticatorTests : IAsyncLifetime
{
    private CoreServicesFixture _fixture = null!;

    public async Task InitializeAsync() => _fixture = await CoreServicesFixture.CreateAsync();

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private IApiTokenAuthenticator Authenticator => _fixture.ApiTokenAuthenticator;

    private Task<CreatedApiToken> CreateAsync(string name = "agent", ApiTokenScope scope = ApiTokenScope.Read, int? days = 90) =>
        _fixture.ApiTokens.CreateAsync(name, scope, days, "password123");

    private async Task<ApiToken> RowAsync(Guid id)
    {
        await using var db = await _fixture.DbContextFactory.CreateDbContextAsync();
        return await db.ApiTokens.AsNoTracking().SingleAsync(t => t.Id == id);
    }

    [Fact]
    public async Task A_valid_secret_authenticates_as_the_tokens_user_with_its_scope()
    {
        var created = await CreateAsync(scope: ApiTokenScope.ReadWrite);

        var result = await Authenticator.AuthenticateAsync(created.Secret);

        Assert.NotNull(result);
        Assert.Equal(_fixture.UserAId, result.User.Id);
        Assert.Equal("user-a", result.User.Username);
        Assert.Equal(created.Token.Id, result.TokenId);
        Assert.Equal(ApiTokenScope.ReadWrite, result.Scope);
    }

    [Fact]
    public async Task Each_secret_authenticates_as_its_own_user()
    {
        var alices = await CreateAsync("alices");
        _fixture.ActAsUserB();
        var bobs = await CreateAsync("bobs");

        Assert.Equal(_fixture.UserAId, (await Authenticator.AuthenticateAsync(alices.Secret))!.User.Id);
        Assert.Equal(_fixture.UserBId, (await Authenticator.AuthenticateAsync(bobs.Secret))!.User.Id);
    }

    [Fact]
    public async Task Wrong_malformed_and_missing_secrets_are_rejected()
    {
        var created = await CreateAsync();

        Assert.Null(await Authenticator.AuthenticateAsync(null));
        Assert.Null(await Authenticator.AuthenticateAsync(""));
        Assert.Null(await Authenticator.AuthenticateAsync("jnt_"));
        Assert.Null(await Authenticator.AuthenticateAsync("not-a-token"));
        Assert.Null(await Authenticator.AuthenticateAsync(created.Secret[..^1]));
        Assert.Null(await Authenticator.AuthenticateAsync(created.Secret + "x"));
        Assert.Null(await Authenticator.AuthenticateAsync(ApiTokenSecret.Generate())); // well formed, never issued
        // The stored hash is not a credential.
        Assert.Null(await Authenticator.AuthenticateAsync((await RowAsync(created.Token.Id)).TokenHash));
    }

    [Fact]
    public async Task An_expired_token_is_rejected_from_the_moment_it_expires()
    {
        var created = await CreateAsync(days: 30);
        Assert.NotNull(await Authenticator.AuthenticateAsync(created.Secret));

        _fixture.Clock.Advance(TimeSpan.FromDays(30).Add(TimeSpan.FromMinutes(1)));

        Assert.Null(await Authenticator.AuthenticateAsync(created.Secret));
    }

    [Fact]
    public async Task A_token_that_never_expires_keeps_working()
    {
        var created = await CreateAsync(days: null);

        _fixture.Clock.Advance(TimeSpan.FromDays(365 * 5));

        Assert.NotNull(await Authenticator.AuthenticateAsync(created.Secret));
    }

    [Fact]
    public async Task A_revoked_token_is_rejected_at_once()
    {
        var created = await CreateAsync();
        Assert.NotNull(await Authenticator.AuthenticateAsync(created.Secret));

        await _fixture.ApiTokens.RevokeAsync(created.Token.Id);

        Assert.Null(await Authenticator.AuthenticateAsync(created.Secret));
    }

    [Fact]
    public async Task A_deleted_user_is_rejected()
    {
        var doomed = await _fixture.CreateUserAsync("doomed-agent");
        _fixture.ActAs(doomed);
        var created = await CreateAsync();
        Assert.NotNull(await Authenticator.AuthenticateAsync(created.Secret));

        await _fixture.UserRepository.DeleteUserAsync(doomed);

        Assert.Null(await Authenticator.AuthenticateAsync(created.Secret));
    }

    [Fact]
    public async Task A_role_change_shows_on_the_next_call()
    {
        var created = await CreateAsync();
        Assert.Equal(UserRole.Member, (await Authenticator.AuthenticateAsync(created.Secret))!.User.Role);

        await using (var db = await _fixture.DbContextFactory.CreateDbContextAsync())
        {
            await db.Users.Where(u => u.Id == _fixture.UserAId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.Admin));
        }

        Assert.Equal(UserRole.Admin, (await Authenticator.AuthenticateAsync(created.Secret))!.User.Role);
    }

    [Fact]
    public async Task LastUsedAt_is_written_on_first_use_and_then_at_most_once_a_minute()
    {
        var created = await CreateAsync();
        Assert.Null((await RowAsync(created.Token.Id)).LastUsedAt);

        await Authenticator.AuthenticateAsync(created.Secret);
        var first = (await RowAsync(created.Token.Id)).LastUsedAt;
        Assert.NotNull(first);

        // Within the minute: not written again.
        _fixture.Clock.Advance(TimeSpan.FromSeconds(30));
        await Authenticator.AuthenticateAsync(created.Secret);
        Assert.Equal(first, (await RowAsync(created.Token.Id)).LastUsedAt);

        // Past it: written.
        _fixture.Clock.Advance(ApiTokenAuthenticator.LastUsedGranularity);
        await Authenticator.AuthenticateAsync(created.Secret);
        var third = (await RowAsync(created.Token.Id)).LastUsedAt;
        Assert.True(third > first + TimeSpan.FromSeconds(55), $"{third} should be about 90 s after {first}");
    }

    [Fact]
    public async Task A_rejected_secret_never_writes_last_used()
    {
        var created = await CreateAsync(days: 30);
        _fixture.Clock.Advance(TimeSpan.FromDays(31));

        await Authenticator.AuthenticateAsync(created.Secret);

        Assert.Null((await RowAsync(created.Token.Id)).LastUsedAt);
    }
}
