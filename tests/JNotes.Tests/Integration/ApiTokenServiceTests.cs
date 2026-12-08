using JNotes.Core.Agents;
using JNotes.Core.Data;
using JNotes.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace JNotes.Tests.Integration;

public class ApiTokenServiceTests : IAsyncLifetime
{
    private CoreServicesFixture _fixture = null!;

    public async Task InitializeAsync() => _fixture = await CoreServicesFixture.CreateAsync();

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private IApiTokenService Tokens => _fixture.ApiTokens;

    private async Task<List<ApiToken>> AllRowsAsync()
    {
        await using var db = await _fixture.DbContextFactory.CreateDbContextAsync();
        return await db.ApiTokens.AsNoTracking().ToListAsync();
    }

    [Fact]
    public async Task CreateAsync_returns_a_secret_and_stores_only_its_sha256()
    {
        var created = await Tokens.CreateAsync("Claude Code", ApiTokenScope.Read, 90, "password123");

        Assert.StartsWith("jnt_", created.Secret);
        Assert.True(ApiTokenSecret.LooksLikeSecret(created.Secret));
        Assert.Equal("Claude Code", created.Token.Name);
        Assert.Equal(ApiTokenScope.Read, created.Token.Scope);
        Assert.Null(created.Token.LastUsedAt);

        var row = Assert.Single(await AllRowsAsync());
        Assert.Equal(created.Token.Id, row.Id);
        Assert.Equal(_fixture.UserAId, row.UserId);
        Assert.Equal(ApiTokenSecret.Hash(created.Secret), row.TokenHash);
        Assert.Equal(64, row.TokenHash.Length);
        Assert.Equal(row.TokenHash.ToLowerInvariant(), row.TokenHash);

        // The secret itself is in no column of the table.
        Assert.DoesNotContain(created.Secret, string.Join('|', row.Name, row.TokenHash, row.Scope, row.CreatedAt, row.LastUsedAt, row.ExpiresAt));
        await using var db = await _fixture.DbContextFactory.CreateDbContextAsync();
        var matches = await db.Database
            .SqlQuery<int>($"""SELECT 1 AS "Value" FROM "ApiTokens" t WHERE t::text LIKE {"%" + created.Secret + "%"}""")
            .ToListAsync();
        Assert.Empty(matches);
    }

    [Fact]
    public async Task CreateAsync_makes_a_different_secret_every_time()
    {
        var first = await Tokens.CreateAsync("one", ApiTokenScope.Read, null, "password123");
        var second = await Tokens.CreateAsync("two", ApiTokenScope.Read, null, "password123");

        Assert.NotEqual(first.Secret, second.Secret);
        Assert.NotEqual((await AllRowsAsync())[0].TokenHash, (await AllRowsAsync())[1].TokenHash);
    }

    [Fact]
    public async Task CreateAsync_trims_the_name_and_keeps_the_scope()
    {
        var created = await Tokens.CreateAsync("  laptop  ", ApiTokenScope.ReadWrite, null, "password123");

        Assert.Equal("laptop", created.Token.Name);
        Assert.Equal(ApiTokenScope.ReadWrite, created.Token.Scope);
        Assert.Equal(ApiTokenScope.ReadWrite, Assert.Single(await Tokens.ListAsync()).Scope);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task CreateAsync_refuses_a_blank_name(string? name)
    {
        await Assert.ThrowsAsync<ApiTokenValidationException>(() => Tokens.CreateAsync(name!, ApiTokenScope.Read, 90, "password123"));

        Assert.Empty(await AllRowsAsync());
    }

    [Fact]
    public async Task CreateAsync_accepts_a_name_of_100_characters_and_refuses_101()
    {
        await Tokens.CreateAsync(new string('n', ApiTokenRules.MaxNameLength), ApiTokenScope.Read, 90, "password123");
        await Assert.ThrowsAsync<ApiTokenValidationException>(
            () => Tokens.CreateAsync(new string('n', ApiTokenRules.MaxNameLength + 1), ApiTokenScope.Read, 90, "password123"));

        Assert.Single(await AllRowsAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(ApiTokenRules.MaxExpiryDays + 1)]
    public async Task CreateAsync_refuses_an_expiry_outside_1_to_3650_days(int days)
    {
        await Assert.ThrowsAsync<ApiTokenValidationException>(() => Tokens.CreateAsync("bad expiry", ApiTokenScope.Read, days, "password123"));

        Assert.Empty(await AllRowsAsync());
    }

    [Fact]
    public async Task CreateAsync_refuses_an_unknown_scope()
    {
        await Assert.ThrowsAsync<ApiTokenValidationException>(() => Tokens.CreateAsync("odd", (ApiTokenScope)99, 90, "password123"));

        Assert.Empty(await AllRowsAsync());
    }

    [Fact]
    public async Task CreateAsync_sets_the_expiry_from_the_clock_and_never_means_null()
    {
        var before = _fixture.Clock.GetUtcNow();
        var expiring = await Tokens.CreateAsync("expiring", ApiTokenScope.Read, 30, "password123");
        var forever = await Tokens.CreateAsync("forever", ApiTokenScope.Read, null, "password123");

        Assert.NotNull(expiring.Token.ExpiresAt);
        Assert.InRange(expiring.Token.ExpiresAt.Value, before.AddDays(30), before.AddDays(30).AddMinutes(1));
        Assert.InRange(expiring.Token.CreatedAt, before, before.AddMinutes(1));
        Assert.Null(forever.Token.ExpiresAt);
    }

    [Fact]
    public async Task CreateAsync_returns_the_same_timestamps_the_table_gives_back_even_on_a_clock_with_sub_microsecond_ticks()
    {
        // Linux clocks tick in 100 ns; PostgreSQL timestamptz keeps microseconds. Pin a clock with 7 extra ticks so this
        // fails on every OS, not only where the real clock happens to have sub-microsecond resolution.
        var at = new DateTimeOffset(2026, 12, 7, 9, 49, 5, TimeSpan.Zero).AddTicks(1234567);
        Assert.NotEqual(0, at.Ticks % 10);
        _fixture.Clock.Freeze(at);

        var created = await Tokens.CreateAsync("laptop", ApiTokenScope.ReadWrite, 30, "password123");
        var listed = Assert.Single(await Tokens.ListAsync());

        Assert.Equal(created.Token, listed);
        Assert.Equal(0, created.Token.CreatedAt.Ticks % 10);
        Assert.Equal(0, created.Token.ExpiresAt!.Value.Ticks % 10);
    }

    [Fact]
    public async Task CreateAsync_allows_ten_tokens_per_user_then_refuses_until_one_is_revoked()
    {
        for (var i = 0; i < ApiTokenRules.MaxTokensPerUser; i++)
        {
            await Tokens.CreateAsync($"token {i}", ApiTokenScope.Read, 90, "password123");
        }

        await Assert.ThrowsAsync<ApiTokenValidationException>(() => Tokens.CreateAsync("one too many", ApiTokenScope.Read, 90, "password123"));
        Assert.Equal(ApiTokenRules.MaxTokensPerUser, (await Tokens.ListAsync()).Count);

        // The limit is per user.
        _fixture.ActAsUserB();
        await Tokens.CreateAsync("b's token", ApiTokenScope.Read, 90, "password123");

        _fixture.ActAsUserA();
        Assert.True(await Tokens.RevokeAsync((await Tokens.ListAsync())[0].Id));
        await Tokens.CreateAsync("room again", ApiTokenScope.Read, 90, "password123");
    }

    [Fact]
    public async Task Concurrent_creates_cannot_exceed_the_limit()
    {
        var attempts = Enumerable.Range(0, ApiTokenRules.MaxTokensPerUser + 5)
            .Select(async i =>
            {
                var token = new ApiToken
                {
                    Id = Guid.NewGuid(),
                    UserId = _fixture.UserAId,
                    Name = $"race {i}",
                    TokenHash = ApiTokenSecret.Hash(ApiTokenSecret.Generate()),
                    Scope = ApiTokenScope.Read,
                    CreatedAt = _fixture.Clock.GetUtcNow(),
                };
                return await _fixture.ApiTokenRepository.TryAddAsync(token, ApiTokenRules.MaxTokensPerUser);
            })
            .ToList();

        var results = await Task.WhenAll(attempts);

        Assert.Equal(ApiTokenRules.MaxTokensPerUser, results.Count(added => added));
        Assert.Equal(ApiTokenRules.MaxTokensPerUser, (await AllRowsAsync()).Count);
    }

    [Fact]
    public async Task CreateAsync_needs_the_current_password()
    {
        await Assert.ThrowsAsync<IncorrectPasswordException>(() => Tokens.CreateAsync("wrong", ApiTokenScope.Read, 90, "not-the-password"));
        await Assert.ThrowsAsync<IncorrectPasswordException>(() => Tokens.CreateAsync("none", ApiTokenScope.Read, 90, null));
        await Assert.ThrowsAsync<IncorrectPasswordException>(() => Tokens.CreateAsync("empty", ApiTokenScope.Read, 90, ""));

        Assert.Empty(await AllRowsAsync());
    }

    [Fact]
    public async Task Wrong_passwords_for_a_token_and_for_a_password_change_share_one_limit()
    {
        _fixture.ActAs(await _fixture.CreateUserAsync("token-guesser"));
        for (var i = 0; i < 5; i++)
        {
            await Assert.ThrowsAsync<IncorrectPasswordException>(() => Tokens.CreateAsync("x", ApiTokenScope.Read, 90, "nope"));
            await Assert.ThrowsAsync<IncorrectPasswordException>(() => _fixture.Account.ChangeMyPasswordAsync("nope", "a-new-password"));
        }

        await Assert.ThrowsAsync<TooManyAttemptsException>(() => Tokens.CreateAsync("x", ApiTokenScope.Read, 90, "password123"));
        await Assert.ThrowsAsync<TooManyAttemptsException>(() => _fixture.Account.ChangeMyPasswordAsync("password123", "a-new-password"));
        Assert.Empty(await Tokens.ListAsync());

        _fixture.Clock.Advance(TimeSpan.FromMinutes(15));
        await Tokens.CreateAsync("later", ApiTokenScope.Read, 90, "password123");
        Assert.Single(await Tokens.ListAsync());
    }

    [Fact]
    public async Task CreateAsync_for_an_oidc_only_account_needs_a_recent_sign_in_instead_of_a_password()
    {
        var oidc = await _fixture.UserRepository.CreateUserAsync("oidc-agent", UserRole.Member, "oidc-agent@example.com", password: null);
        _fixture.ActAs(oidc.Id);

        _fixture.SetAuthenticatedAt(null);
        await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => Tokens.CreateAsync("stale", ApiTokenScope.Read, 90, null));

        _fixture.SetAuthenticatedAt(_fixture.Clock.GetUtcNow());
        _fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => Tokens.CreateAsync("too old", ApiTokenScope.Read, 90, null));
        Assert.Empty(await Tokens.ListAsync());

        _fixture.SetAuthenticatedAt(_fixture.Clock.GetUtcNow());
        var created = await Tokens.CreateAsync("fresh", ApiTokenScope.Read, 90, null);

        Assert.Equal("fresh", created.Token.Name);
        Assert.Single(await Tokens.ListAsync());
    }

    [Fact]
    public async Task ListAsync_returns_only_the_callers_tokens_newest_first()
    {
        await Tokens.CreateAsync("older", ApiTokenScope.Read, 90, "password123");
        _fixture.Clock.Advance(TimeSpan.FromMinutes(5));
        await Tokens.CreateAsync("newer", ApiTokenScope.ReadWrite, 90, "password123");
        _fixture.ActAsUserB();
        await Tokens.CreateAsync("bobs", ApiTokenScope.Read, 90, "password123");

        _fixture.ActAsUserA();
        Assert.Equal(["newer", "older"], (await Tokens.ListAsync()).Select(t => t.Name));

        _fixture.ActAsUserB();
        Assert.Equal(["bobs"], (await Tokens.ListAsync()).Select(t => t.Name));
    }

    [Fact]
    public async Task RevokeAsync_deletes_the_callers_token()
    {
        var created = await Tokens.CreateAsync("doomed", ApiTokenScope.Read, 90, "password123");

        Assert.True(await Tokens.RevokeAsync(created.Token.Id));

        Assert.Empty(await Tokens.ListAsync());
        Assert.Empty(await AllRowsAsync());
        Assert.False(await Tokens.RevokeAsync(created.Token.Id)); // already gone
    }

    [Fact]
    public async Task RevokeAsync_of_another_users_token_is_not_found_and_deletes_nothing()
    {
        var created = await Tokens.CreateAsync("alices", ApiTokenScope.Read, 90, "password123");

        _fixture.ActAsUserB();
        Assert.False(await Tokens.RevokeAsync(created.Token.Id));
        Assert.False(await Tokens.RevokeAsync(Guid.NewGuid()));
        Assert.Empty(await Tokens.ListAsync());

        _fixture.ActAsUserA();
        Assert.Single(await Tokens.ListAsync());
        Assert.NotNull(await _fixture.ApiTokenAuthenticator.AuthenticateAsync(created.Secret));
    }

    [Fact]
    public async Task Deleting_the_user_deletes_their_tokens_and_only_theirs()
    {
        var doomed = await _fixture.CreateUserAsync("doomed-user");
        _fixture.ActAs(doomed);
        var doomedToken = await Tokens.CreateAsync("doomed", ApiTokenScope.Read, 90, "password123");
        _fixture.ActAsUserB();
        var survivor = await Tokens.CreateAsync("survivor", ApiTokenScope.Read, 90, "password123");

        await _fixture.UserRepository.DeleteUserAsync(doomed);

        var rows = await AllRowsAsync();
        Assert.Equal(survivor.Token.Id, Assert.Single(rows).Id);
        Assert.Null(await _fixture.ApiTokenAuthenticator.AuthenticateAsync(doomedToken.Secret));
    }

    [Fact]
    public async Task An_admin_password_reset_removes_the_targets_tokens_but_not_anyone_elses()
    {
        var admin = await _fixture.CreateUserAsync("token-admin", UserRole.Admin);
        var target = await _fixture.CreateUserAsync("token-target");
        _fixture.ActAs(target);
        var targetToken = await Tokens.CreateAsync("target's", ApiTokenScope.Read, 90, "password123");
        _fixture.ActAsUserB();
        var bystander = await Tokens.CreateAsync("bystander's", ApiTokenScope.Read, 90, "password123");

        await _fixture.UserManagement.ResetPasswordAsync(target, admin, "a-new-password");

        _fixture.ActAs(target);
        Assert.Empty(await Tokens.ListAsync());
        Assert.Null(await _fixture.ApiTokenAuthenticator.AuthenticateAsync(targetToken.Secret));
        _fixture.ActAsUserB();
        Assert.Single(await Tokens.ListAsync());
        Assert.NotNull(await _fixture.ApiTokenAuthenticator.AuthenticateAsync(bystander.Secret));
    }

    [Fact]
    public async Task A_refused_admin_reset_keeps_the_tokens()
    {
        var member = await _fixture.CreateUserAsync("token-member");
        var admin = await _fixture.CreateUserAsync("token-admin2", UserRole.Admin);
        var target = await _fixture.CreateUserAsync("token-target2");
        _fixture.ActAs(target);
        await Tokens.CreateAsync("kept", ApiTokenScope.Read, 90, "password123");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _fixture.UserManagement.ResetPasswordAsync(target, member, "a-new-password"));
        await Assert.ThrowsAsync<PasswordPolicyException>(() => _fixture.UserManagement.ResetPasswordAsync(target, admin, "short"));

        Assert.Single(await Tokens.ListAsync());
    }

    [Fact]
    public async Task A_self_service_password_change_keeps_the_tokens()
    {
        var created = await Tokens.CreateAsync("survives", ApiTokenScope.Read, 90, "password123");

        await _fixture.Account.ChangeMyPasswordAsync("password123", "a-brand-new-password");

        Assert.Single(await Tokens.ListAsync());
        Assert.NotNull(await _fixture.ApiTokenAuthenticator.AuthenticateAsync(created.Secret));
    }
}
