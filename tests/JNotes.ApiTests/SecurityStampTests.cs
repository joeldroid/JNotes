using System.Net;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;
using JNotes.Core.Data;
using JNotes.Core.Users;
using JNotes.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.ApiTests;

[Collection(ApiCollection.Name)]
public class SecurityStampTests(ApiAppFixture app)
{
    private const string NewPassword = "a-long-new-password";

    [Fact]
    public async Task Changing_the_password_signs_out_every_other_session()
    {
        var user = await app.CreateThrowawayUserAsync();
        var a = await ApiTestClient.SignInAsync(app, user);
        var b = await ApiTestClient.SignInAsync(app, user);

        var change = await a.SendJsonAsync(HttpMethod.Post, "/api/account/password", new ChangePasswordRequest(user.Password, NewPassword));
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);

        var rejected = await b.GetAsync("/api/notes");
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        Assert.Null(rejected.Headers.Location);
        var session = await ApiTestClient.ReadAsync<SessionInfo>(await b.GetAsync("/api/session"));
        Assert.False(session.IsAuthenticated);
    }

    [Fact]
    public async Task Changing_the_password_keeps_the_current_session_signed_in()
    {
        var user = await app.CreateThrowawayUserAsync();
        var a = await ApiTestClient.SignInAsync(app, user);
        var tokenBefore = a.CsrfToken;

        var change = await a.SendJsonAsync(HttpMethod.Post, "/api/account/password", new ChangePasswordRequest(user.Password, NewPassword));

        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        var cookieName = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>()
            .Get(Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationDefaults.AuthenticationScheme).Cookie.Name!;
        Assert.True(change.Headers.TryGetValues("Set-Cookie", out var setCookies));
        Assert.Contains(setCookies, c => c.StartsWith(cookieName + "=", StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync("/api/notes")).StatusCode);
        // The antiforgery token fetched before the change is still valid for a write.
        var create = await a.SendJsonAsync(HttpMethod.Post, "/api/notes", new CreateNoteRequest("kept", [], ""), token: tokenBefore);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
    }

    [Fact]
    public async Task An_admin_password_reset_signs_the_target_out_everywhere()
    {
        var target = await app.CreateThrowawayUserAsync();
        var t1 = await ApiTestClient.SignInAsync(app, target);
        var t2 = await ApiTestClient.SignInAsync(app, target);
        var admin = await ApiTestClient.SignInAsync(app, app.Admin);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserManagementService>()
                .ResetPasswordAsync(target.Id, app.Admin.Id, NewPassword);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await t1.GetAsync("/api/notes")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await t2.GetAsync("/api/notes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/notes")).StatusCode);
    }

    [Fact]
    public async Task A_cookie_without_a_security_stamp_is_401()
    {
        var principal = TestAuthCookie.WithoutStamp(app.Alice.Id, app.Alice.Username, nameof(UserRole.Member));
        var (name, value) = TestAuthCookie.Create(app.Services, principal);
        using var http = app.CreateClientWithCookie(name, value);

        var response = await http.GetAsync("/api/notes");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var setCookies));
        Assert.Contains(setCookies, c => c.StartsWith(name + "=;", StringComparison.Ordinal) || c.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_cookie_with_a_stale_security_stamp_is_401()
    {
        var user = await app.CreateThrowawayUserAsync();
        UserAccount account;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            account = (await scope.ServiceProvider.GetRequiredService<IUserRepository>().GetUserByIdAsync(user.Id))!;
        }

        var (name, value) = TestAuthCookie.Create(app.Services, TestAuthCookie.WithStamp(account, SecurityStamp.New()));
        using var http = app.CreateClientWithCookie(name, value);

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/notes")).StatusCode);
    }

    [Fact]
    public async Task A_stampless_cookie_does_not_redirect_loop_on_login_or_session()
    {
        var (name, value) = TestAuthCookie.Create(app.Services, TestAuthCookie.WithoutStamp(app.Alice.Id, app.Alice.Username, nameof(UserRole.Member)));
        using var http = app.CreateClientWithCookie(name, value);

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/login")).StatusCode);

        var session = await ApiTestClient.ReadAsync<SessionInfo>(await http.GetAsync("/api/session"));
        Assert.False(session.IsAuthenticated);
    }
}
