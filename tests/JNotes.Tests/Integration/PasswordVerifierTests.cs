using System.Net;
using JNotes.Core.Data;
using JNotes.Core.Users;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace JNotes.Tests.Integration;

/// <summary>The limited password check against the real database, so the account key follows the real collation.</summary>
public class PasswordVerifierTests : IAsyncLifetime
{
    private CoreServicesFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = await CoreServicesFixture.CreateAsync();
        _fixture.Clock.Freeze(DateTimeOffset.UtcNow);
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private IPasswordVerifier Verifier => _fixture.Scope.ServiceProvider.GetRequiredService<IPasswordVerifier>();

    private Task<UserAccount?> VerifyAsync(string username, string password, IPAddress? address = null) =>
        Verifier.VerifyAsync(username, password, address);

    private async Task SpendAsync(string username, int attempts = 10)
    {
        for (var i = 0; i < attempts; i++)
        {
            Assert.Null(await VerifyAsync(username, "wrong-password"));
        }
    }

    [Fact]
    public async Task A_right_password_returns_the_account_and_starts_the_count_over()
    {
        var id = await _fixture.CreateUserAsync("starts-over");

        for (var round = 0; round < 3; round++)
        {
            await SpendAsync("starts-over", 9);
            Assert.Equal(id, (await VerifyAsync("starts-over", "password123"))!.Id);
        }
    }

    [Fact]
    public async Task Every_spelling_the_collation_accepts_shares_one_counter()
    {
        await _fixture.CreateUserAsync("variants");
        // The collation, not ToLowerInvariant, decides which spellings are the account: a soft hyphen and a zero-width
        // space are ignored, and a fullwidth letter equals the ordinary one.
        string[] spellings = ["VARIANTS", "vari­ants", "vari​ants", "ｖariants", "Variants"];
        foreach (var spelling in spellings)
        {
            Assert.NotNull(await VerifyAsync(spelling, "password123"));
        }

        foreach (var spelling in spellings)
        {
            await SpendAsync(spelling, 2);
        }

        await Assert.ThrowsAsync<TooManyAttemptsException>(() => VerifyAsync("variants", "password123"));
    }

    [Fact]
    public async Task Unknown_names_and_accounts_without_a_password_are_refused_exactly_like_real_ones()
    {
        await _fixture.CreateUserAsync("has-password");
        await _fixture.UserRepository.CreateUserAsync("oidc-guessed", UserRole.Member, "oidc-guessed@example.com", password: null);

        var refusals = new List<(string, TimeSpan?)>();
        foreach (var name in new[] { "has-password", "oidc-guessed", "nobody-at-all" })
        {
            await SpendAsync(name);
            var refusal = await Assert.ThrowsAsync<TooManyAttemptsException>(() => VerifyAsync(name, "password123"));
            refusals.Add((refusal.Message, refusal.RetryAfter));
        }

        Assert.Equal(("Too many failed sign-in attempts. Try again in 15 minutes.", TimeSpan.FromMinutes(15)), Assert.Single(refusals.Distinct()));
    }

    [Fact]
    public async Task Guesses_at_an_oidc_only_username_do_not_stop_what_a_recent_sign_in_allows()
    {
        var oidc = await _fixture.UserRepository.CreateUserAsync("oidc-flooded", UserRole.Member, "flooded@example.com", password: null);
        await SpendAsync("oidc-flooded");
        await Assert.ThrowsAsync<TooManyAttemptsException>(() => VerifyAsync("oidc-flooded", "x"));

        _fixture.ActAs(oidc.Id);
        _fixture.SetAuthenticatedAt(_fixture.Clock.GetUtcNow());
        await _fixture.ApiTokens.CreateAsync("agent", ApiTokenScope.Read, 90, null);
        await _fixture.Account.ChangeMyPasswordAsync(null, "first-password");

        Assert.NotNull(await _fixture.UserRepository.VerifyPasswordAsync("oidc-flooded", "first-password"));
    }

    [Fact]
    public async Task A_flood_of_made_up_names_leaves_an_existing_account_able_to_sign_in_and_still_limited()
    {
        var id = await _fixture.CreateUserAsync("flood-survivor");
        // The real verifier and database, with a cap small enough to flood.
        var limiter = new PasswordAttemptLimiter(
            Options.Create(new PasswordAttemptLimitOptions { MaxTrackedUnknownNames = 3 }),
            _fixture.Clock,
            NullLogger<PasswordAttemptLimiter>.Instance);
        var verifier = new PasswordVerifier(_fixture.UserRepository, limiter);
        for (var i = 0; i < 20; i++)
        {
            Assert.Null(await verifier.VerifyAsync($"made-up-{i}", "wrong-password", null));
        }

        Assert.Equal(id, (await verifier.VerifyAsync("flood-survivor", "password123", null))!.Id);
        for (var i = 0; i < 10; i++)
        {
            Assert.Null(await verifier.VerifyAsync("flood-survivor", "wrong-password", null));
        }

        for (var i = 20; i < 40; i++)
        {
            Assert.Null(await verifier.VerifyAsync($"made-up-{i}", "wrong-password", null));
        }

        await Assert.ThrowsAsync<TooManyAttemptsException>(() => verifier.VerifyAsync("flood-survivor", "password123", null));
    }

    [Fact]
    public async Task Parallel_guesses_cannot_exceed_the_limit()
    {
        await _fixture.CreateUserAsync("hammered");

        var attempts = Enumerable.Range(0, 30)
            .Select(_ => Task.Run(async () =>
            {
                try
                {
                    await VerifyAsync("hammered", "wrong-password");
                    return true;
                }
                catch (TooManyAttemptsException)
                {
                    return false;
                }
            }))
            .ToList();
        var checkedGuesses = (await Task.WhenAll(attempts)).Count(wasChecked => wasChecked);

        Assert.Equal(10, checkedGuesses);
    }

    [Fact]
    public async Task Fifty_failures_from_one_public_address_refuse_it_for_every_account()
    {
        await _fixture.CreateUserAsync("bystander");
        var attacker = IPAddress.Parse("203.0.113.9");
        for (var i = 0; i < 50; i++)
        {
            Assert.Null(await VerifyAsync($"sprayed-{i}", "wrong-password", attacker));
        }

        await Assert.ThrowsAsync<TooManyAttemptsException>(() => VerifyAsync("bystander", "password123", attacker));
        Assert.NotNull(await VerifyAsync("bystander", "password123", IPAddress.Parse("203.0.113.10")));
        Assert.NotNull(await VerifyAsync("bystander", "password123", IPAddress.Parse("192.168.1.5")));
    }
}
