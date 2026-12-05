using System.Net;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;
using JNotes.Core.Data;
using JNotes.Core.Users;
using JNotes.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.ApiTests;

[Collection(ApiCollection.Name)]
public class AccountApiTests(ApiAppFixture app)
{
    private static string UniqueEmail() => $"{Guid.NewGuid():N}@example.com";

    [Fact]
    public async Task Get_account_returns_my_account()
    {
        var client = await ApiTestClient.SignInAsync(app, app.Alice);

        var me = await ApiTestClient.ReadAsync<MyAccount>(await client.GetAsync("/api/account"));

        Assert.Equal(app.Alice.Id, me.Id);
        Assert.Equal("alice", me.Username);
        Assert.False(me.IsAdmin);
        Assert.True(me.HasPassword);
        Assert.Equal("alice", me.DisplayName);
    }

    [Fact]
    public async Task A_member_clearing_or_changing_their_email_is_400_invalid_operation()
    {
        var member = await app.CreateThrowawayUserAsync(UserRole.Member, UniqueEmail());
        var client = await ApiTestClient.SignInAsync(app, member);

        var cleared = await client.SendJsonAsync(HttpMethod.Put, "/api/account/profile", new UpdateProfileRequest(null, null, null));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.InvalidOperation, cleared);

        var changed = await client.SendJsonAsync(HttpMethod.Put, "/api/account/profile", new UpdateProfileRequest("A", null, UniqueEmail()));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.InvalidOperation, changed);

        var me = await ApiTestClient.ReadAsync<MyAccount>(await client.GetAsync("/api/account"));
        Assert.NotNull(me.Email);
        Assert.Null(me.FirstName);
    }

    [Fact]
    public async Task A_member_may_update_their_name_with_the_same_email()
    {
        var email = UniqueEmail();
        var member = await app.CreateThrowawayUserAsync(UserRole.Member, email);
        var client = await ApiTestClient.SignInAsync(app, member);

        var response = await client.SendJsonAsync(HttpMethod.Put, "/api/account/profile", new UpdateProfileRequest("Mem", "Ber", email));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var me = await ApiTestClient.ReadAsync<MyAccount>(await client.GetAsync("/api/account"));
        Assert.Equal("Mem", me.DisplayName);
        Assert.Equal("MB", me.Initials);
    }

    [Fact]
    public async Task An_admin_can_change_their_email_but_not_to_one_already_in_use()
    {
        var admin = await app.CreateThrowawayUserAsync(UserRole.Admin, UniqueEmail());
        var taken = UniqueEmail();
        await app.CreateThrowawayUserAsync(UserRole.Member, taken);
        var client = await ApiTestClient.SignInAsync(app, admin);

        var fresh = UniqueEmail();
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await client.SendJsonAsync(HttpMethod.Put, "/api/account/profile", new UpdateProfileRequest(null, null, fresh))).StatusCode);
        Assert.Equal(fresh, (await ApiTestClient.ReadAsync<MyAccount>(await client.GetAsync("/api/account"))).Email);

        var duplicate = await client.SendJsonAsync(HttpMethod.Put, "/api/account/profile", new UpdateProfileRequest(null, null, taken));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.Conflict, ApiErrorCodes.DuplicateEmail, duplicate);
    }

    [Fact]
    public async Task An_oidc_only_account_without_a_recent_sign_in_gets_403_reauth_required()
    {
        var user = await app.CreateOidcOnlyUserAsync();
        var (name, value) = await TestAuthCookie.ForUserAsync(app.Services, user.Id, DateTimeOffset.UtcNow.AddHours(-1));
        var client = await ApiTestClient.FromCookieAsync(app, user, name, value);

        var me = await ApiTestClient.ReadAsync<MyAccount>(await client.GetAsync("/api/account"));
        Assert.False(me.HasPassword);
        Assert.True(me.MustReauthenticateToSetPassword);

        var response = await client.SendJsonAsync(HttpMethod.Post, "/api/account/password", new ChangePasswordRequest(null, "a-long-new-password"));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.Forbidden, ApiErrorCodes.ReauthRequired, response);

        await using var scope = app.Services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        Assert.Null(await repository.VerifyPasswordAsync(user.Username, "a-long-new-password"));
    }

    [Fact]
    public async Task An_oidc_only_account_that_signed_in_recently_may_set_a_first_password()
    {
        var user = await app.CreateOidcOnlyUserAsync();
        var (name, value) = await TestAuthCookie.ForUserAsync(app.Services, user.Id, DateTimeOffset.UtcNow);
        var client = await ApiTestClient.FromCookieAsync(app, user, name, value);

        var response = await client.SendJsonAsync(HttpMethod.Post, "/api/account/password", new ChangePasswordRequest(null, "a-long-new-password"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var me = await ApiTestClient.ReadAsync<MyAccount>(await client.GetAsync("/api/account"));
        Assert.True(me.HasPassword);
        using var http = app.CreateClient();
        await ApiTestClient.LoginAsync(http, user.Username, "a-long-new-password");
    }

    [Fact]
    public async Task Changing_the_password_checks_the_current_one_and_the_minimum_length()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);

        var wrong = await client.SendJsonAsync(HttpMethod.Post, "/api/account/password", new ChangePasswordRequest("not-my-password", "a-long-new-password"));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.IncorrectPassword, wrong);

        var tooShort = await client.SendJsonAsync(HttpMethod.Post, "/api/account/password", new ChangePasswordRequest(user.Password, "short"));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.PasswordPolicy, tooShort);

        var ok = await client.SendJsonAsync(HttpMethod.Post, "/api/account/password", new ChangePasswordRequest(user.Password, "a-long-new-password"));
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);

        // The real /login form accepts the new password (and only it).
        using var http = app.CreateClient();
        await ApiTestClient.LoginAsync(http, user.Username, "a-long-new-password");
        using var stale = app.CreateClient();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApiTestClient.LoginAsync(stale, user.Username, user.Password));
    }

    [Fact]
    public async Task The_theme_defaults_to_System_and_can_be_changed()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);

        Assert.Contains("\"theme\":\"System\"", await (await client.GetAsync("/api/account")).Content.ReadAsStringAsync());

        var response = await client.SendJsonAsync(HttpMethod.Put, "/api/account/theme", new SetThemeRequest(ThemePreference.Dark));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains("\"theme\":\"Dark\"", await (await client.GetAsync("/api/account")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_unknown_theme_is_400_validation_and_changes_nothing()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);

        // A numeric value outside the enum deserializes, so the endpoint has to refuse it itself.
        var response = await client.SendJsonAsync(HttpMethod.Put, "/api/account/theme", new SetThemeRequest((ThemePreference)7));

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Validation, response);
        var me = await ApiTestClient.ReadAsync<MyAccount>(await client.GetAsync("/api/account"));
        Assert.Equal(ThemePreference.System, me.Theme);
    }

    [Fact]
    public async Task One_users_theme_does_not_change_anothers()
    {
        var first = await app.CreateThrowawayUserAsync();
        var second = await app.CreateThrowawayUserAsync();
        var firstClient = await ApiTestClient.SignInAsync(app, first);
        var secondClient = await ApiTestClient.SignInAsync(app, second);

        var response = await firstClient.SendJsonAsync(HttpMethod.Put, "/api/account/theme", new SetThemeRequest(ThemePreference.Light));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var me = await ApiTestClient.ReadAsync<MyAccount>(await secondClient.GetAsync("/api/account"));
        Assert.Equal(ThemePreference.System, me.Theme);
    }

    [Fact]
    public async Task Setting_the_theme_without_the_antiforgery_header_is_400_antiforgery()
    {
        var client = await ApiTestClient.SignInAsync(app, app.Alice);

        var response = await client.SendJsonAsync(HttpMethod.Put, "/api/account/theme", new SetThemeRequest(ThemePreference.Dark), csrf: false);

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Antiforgery, response);
    }
}
