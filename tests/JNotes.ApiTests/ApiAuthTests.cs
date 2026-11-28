using System.Net;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;
using JNotes.Core.Data;
using JNotes.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.ApiTests;

[Collection(ApiCollection.Name)]
public class ApiAuthTests(ApiAppFixture app)
{
    [Fact]
    public async Task Anonymous_request_gets_401_with_no_redirect_and_no_html()
    {
        using var http = app.CreateClient();

        var response = await http.GetAsync("/api/notes");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.NotEqual("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Anonymous_session_reports_not_authenticated_and_hands_out_no_token()
    {
        using var http = app.CreateClient();

        var response = await http.GetAsync("/api/session");
        var session = await ApiTestClient.ReadAsync<SessionInfo>(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(session.IsAuthenticated);
        Assert.Null(session.AntiforgeryToken);
        Assert.Equal("UTC", session.TimeZoneId);
        Assert.False(session.PdfExportEnabled);
    }

    [Fact]
    public async Task Signed_in_session_carries_identity_and_a_token()
    {
        var client = await ApiTestClient.SignInAsync(app, app.Alice);

        var session = await ApiTestClient.ReadAsync<SessionInfo>(await client.GetAsync("/api/session"));

        Assert.True(session.IsAuthenticated);
        Assert.Equal(app.Alice.Id, session.UserId);
        Assert.Equal("alice", session.Username);
        Assert.Equal("Member", session.Role);
        Assert.False(string.IsNullOrEmpty(session.AntiforgeryToken));
    }

    [Fact]
    public async Task Post_without_the_antiforgery_header_is_400_antiforgery()
    {
        var client = await ApiTestClient.SignInAsync(app, app.Alice);

        var response = await client.SendJsonAsync(HttpMethod.Post, "/api/notes", new CreateNoteRequest("x", [], ""), csrf: false);

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Antiforgery, response);
    }

    [Fact]
    public async Task Post_with_another_users_token_is_400()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var bob = await ApiTestClient.SignInAsync(app, app.Bob);

        var response = await alice.SendJsonAsync(HttpMethod.Post, "/api/notes", new CreateNoteRequest("x", [], ""), token: bob.CsrfToken);

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Antiforgery, response);
    }

    [Fact]
    public async Task Gets_do_not_need_the_antiforgery_header()
    {
        var client = await ApiTestClient.SignInAsync(app, app.Alice);

        var response = await client.SendAsync(HttpMethod.Get, "/api/notes", csrf: false);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_deleted_users_next_call_is_401()
    {
        var doomed = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, doomed);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/notes")).StatusCode);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserManagementService>().DeleteUserAsync(doomed.Id, app.Admin.Id);
        }

        var response = await client.GetAsync("/api/notes");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task A_role_change_invalidates_the_old_cookie()
    {
        var user = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, user);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/notes")).StatusCode);

        var dbFactory = app.Services.GetRequiredService<IDbContextFactory<JNotesDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var account = await db.Users.SingleAsync(u => u.Id == user.Id);
            account.Role = UserRole.Admin;
            await db.SaveChangesAsync();
        }

        var response = await client.GetAsync("/api/notes");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
