using System.Net;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;
using JNotes.Core.Data;
using Microsoft.Extensions.Logging;

namespace JNotes.ApiTests;

/// <summary>
/// The failed-attempt limit over HTTP, at the shipped numbers (10 per account in 15 minutes). Every test uses its own names:
/// the host, and so the counters, are shared by the whole collection.
/// </summary>
[Collection(ApiCollection.Name)]
public class SignInThrottleApiTests(ApiAppFixture app)
{
    private const string Invalid = "Invalid username or password.";
    private const string Throttled = "Too many failed sign-in attempts. Try again in 15 minutes.";

    private static string UnknownName() => "nobody" + Guid.NewGuid().ToString("N")[..12];

    private async Task SpendAtLoginAsync(string username, int attempts = 10)
    {
        var http = app.CreateClient();
        for (var i = 0; i < attempts; i++)
        {
            var response = await ApiTestClient.PostLoginFormAsync(http, username, "wrong-password");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(Invalid, await response.Content.ReadAsStringAsync());
        }
    }

    private static async Task<string> AssertThrottledPageAsync(HttpResponseMessage response)
    {
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        // The login page itself, not the /not-found page the status-code middleware re-executes for bare errors.
        Assert.Contains("Welcome to JNotes", html);
        Assert.Contains(Throttled, html);
        Assert.DoesNotContain(Invalid, html);
        AssertRetryAfter(response);
        return html;
    }

    private static void AssertRetryAfter(HttpResponseMessage response)
    {
        var value = Assert.Single(response.Headers.GetValues("Retry-After"));
        Assert.InRange(int.Parse(value, System.Globalization.CultureInfo.InvariantCulture), 840, 900);
    }

    [Fact]
    public async Task After_ten_wrong_passwords_even_the_right_one_is_429_and_signs_nobody_in()
    {
        var victim = await app.CreateThrowawayUserAsync();
        var other = await app.CreateThrowawayUserAsync();
        await SpendAtLoginAsync(victim.Username);

        var http = app.CreateClient();
        var response = await ApiTestClient.PostLoginFormAsync(http, victim.Username, victim.Password);

        await AssertThrottledPageAsync(response);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/account")).StatusCode);
        await ApiTestClient.SignInAsync(app, other);
    }

    [Fact]
    public async Task Other_casing_and_surrounding_spaces_count_toward_the_same_account()
    {
        var victim = await app.CreateThrowawayUserAsync();
        await SpendAtLoginAsync(victim.Username.ToUpperInvariant(), 5);
        await SpendAtLoginAsync($"  {victim.Username}  ", 5);

        await AssertThrottledPageAsync(await ApiTestClient.PostLoginFormAsync(app.CreateClient(), victim.Username, victim.Password));
    }

    [Fact]
    public async Task An_unknown_username_is_throttled_exactly_like_a_real_one()
    {
        var name = UnknownName();
        await SpendAtLoginAsync(name);

        await AssertThrottledPageAsync(await ApiTestClient.PostLoginFormAsync(app.CreateClient(), name, "wrong-password"));
    }

    [Fact]
    public async Task The_api_password_checks_share_the_limit_and_answer_429_too_many_attempts()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);
        for (var i = 0; i < 10; i++)
        {
            var wrong = await client.SendJsonAsync(HttpMethod.Post, ApiRoutes.AccountPassword, new ChangePasswordRequest("nope", "a-long-new-password"));
            await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.IncorrectPassword, wrong);
        }

        var change = await client.SendJsonAsync(HttpMethod.Post, ApiRoutes.AccountPassword, new ChangePasswordRequest(user.Password, "a-long-new-password"));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.TooManyRequests, ApiErrorCodes.TooManyAttempts, change);
        AssertRetryAfter(change);
        Assert.Contains(Throttled, await change.Content.ReadAsStringAsync());

        var create = await client.SendJsonAsync(
            HttpMethod.Post, ApiRoutes.AccountTokens, new CreateApiTokenRequest("agent", ApiTokenScope.Read, 90, user.Password));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.TooManyRequests, ApiErrorCodes.TooManyAttempts, create);
        AssertRetryAfter(create);

        // The same counter closes /login; the session already open is untouched.
        await AssertThrottledPageAsync(await ApiTestClient.PostLoginFormAsync(app.CreateClient(), user.Username, user.Password));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/account")).StatusCode);
    }

    [Fact]
    public async Task One_warning_per_throttled_name_and_no_password_or_unknown_name_in_any_log()
    {
        var user = await app.CreateThrowawayUserAsync();
        var typed = UnknownName();
        const string guess = "a-distinctive-wrong-password-4821";
        var http = app.CreateClient();
        foreach (var name in new[] { user.Username, typed })
        {
            for (var i = 0; i < 13; i++)
            {
                await ApiTestClient.PostLoginFormAsync(http, name, guess);
            }
        }

        var records = app.Logs.Records;
        var warning = Assert.Single(records, r => r.Level == LogLevel.Warning && r.Message.Contains(user.Username));
        Assert.Equal($"Password attempts are being throttled for {user.Username} after 10 failures.", warning.Message);
        Assert.Contains(records, r => r.Message == "Password attempts are being throttled for an unknown username after 10 failures.");
        Assert.DoesNotContain(records, r => r.Message.Contains(typed) || r.Message.Contains(guess) || r.Message.Contains(user.Password));
    }
}
