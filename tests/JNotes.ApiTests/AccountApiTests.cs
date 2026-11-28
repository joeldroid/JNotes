using System.Net;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;
using JNotes.Core.Data;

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
}
