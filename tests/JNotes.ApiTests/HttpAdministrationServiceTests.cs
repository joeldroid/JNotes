using JNotes.ApiTests.Infrastructure;
using JNotes.Client.Api;
using JNotes.Client.Auth;

namespace JNotes.ApiTests;

/// <summary>
/// The browser's <see cref="HttpAdministrationService"/> over the in-process server: the page catches the same typed
/// exceptions Core throws.
/// </summary>
[Collection(ApiCollection.Name)]
public class HttpAdministrationServiceTests(ApiAppFixture app)
{
    private const string Password = "a-long-enough-password";

    private sealed class RecordingUnauthorizedHandler : IUnauthorizedHandler
    {
        public int Calls { get; private set; }

        public void OnUnauthorized() => Calls++;
    }

    private sealed record Client(HttpAdministrationService Admin, RecordingUnauthorizedHandler Unauthorized);

    private static async Task<Client> ClientForAsync(HttpClient http)
    {
        var session = new ClientSession(http);
        await session.LoadAsync();
        var unauthorized = new RecordingUnauthorizedHandler();
        return new Client(new HttpAdministrationService(new JNotesApiClient(http, session, unauthorized)), unauthorized);
    }

    private async Task<Client> ClientForAsync(ApiUser user) => await ClientForAsync((await ApiTestClient.SignInAsync(app, user)).Http);

    private static string UniqueName() => "svc" + Guid.NewGuid().ToString("N")[..12];

    [Fact]
    public async Task Users_round_trip_through_the_http_service()
    {
        var admin = (await ClientForAsync(app.Admin)).Admin;
        var name = UniqueName();

        var created = await admin.CreateUserAsync(name, false, null, Password);
        await admin.UpdateUserProfileAsync(created.Id, "First", null, null);
        await admin.ResetUserPasswordAsync(created.Id, "another-password");
        var listed = Assert.Single(await admin.ListUsersAsync(), u => u.Id == created.Id);
        await admin.DeleteUserAsync(created.Id);

        Assert.Equal("First", listed.FirstName);
        Assert.DoesNotContain(await admin.ListUsersAsync(), u => u.Id == created.Id);
    }

    [Fact]
    public async Task Overview_settings_and_maintenance_round_trip()
    {
        var admin = (await ClientForAsync(app.Admin)).Admin;

        var overview = await admin.GetOverviewAsync();
        await admin.SetImageCleanupIntervalDaysAsync(overview.ImageCleanupIntervalDays);
        await admin.SetPasswordAuthEnabledAsync(true);
        var rescan = await admin.RescanMyNotesAsync();
        var cleanup = await admin.CleanUpImagesNowAsync();

        Assert.NotEmpty(overview.NotesFolderPath);
        Assert.NotNull(rescan.Errors);
        Assert.NotNull(cleanup.LastRunUtc);
    }

    [Fact]
    public async Task Refusals_arrive_as_the_exceptions_Core_throws()
    {
        var admin = (await ClientForAsync(app.Admin)).Admin;

        var duplicate = await Assert.ThrowsAsync<DuplicateUsernameException>(() => admin.CreateUserAsync("alice", false, null, Password));
        Assert.Equal("alice", duplicate.Username);
        await Assert.ThrowsAsync<InvalidUsernameException>(() => admin.CreateUserAsync("Upper", false, null, Password));
        await Assert.ThrowsAsync<AdminValidationException>(() => admin.CreateUserAsync(UniqueName(), false, null, null));
        await Assert.ThrowsAsync<PasswordPolicyException>(() => admin.CreateUserAsync(UniqueName(), false, null, "short"));
        await Assert.ThrowsAsync<InvalidEmailException>(() => admin.CreateUserAsync(UniqueName(), false, "nope", Password));
        var email = await Assert.ThrowsAsync<DuplicateEmailException>(
            () => admin.CreateUserAsync(UniqueName(), false, "admin@example.com", Password));
        Assert.Equal("admin@example.com", email.Email);
        await Assert.ThrowsAsync<CannotDeleteSelfException>(() => admin.DeleteUserAsync(app.Admin.Id));
        await Assert.ThrowsAsync<UserNotFoundException>(() => admin.UpdateUserProfileAsync(Guid.NewGuid(), "a", "b", null));
        await Assert.ThrowsAsync<UserNotFoundException>(() => admin.ResetUserPasswordAsync(Guid.NewGuid(), Password));
        await Assert.ThrowsAsync<InvalidOperationException>(() => admin.ResetUserPasswordAsync(app.Admin.Id, Password));
        await Assert.ThrowsAsync<AdminValidationException>(() => admin.SetImageCleanupIntervalDaysAsync(366));
        await Assert.ThrowsAsync<InvalidOperationException>(() => admin.SetPasswordAuthEnabledAsync(false));
    }

    [Fact]
    public async Task A_member_is_refused_with_403()
    {
        var alice = await ClientForAsync(app.Alice);

        var refused = await Assert.ThrowsAsync<ApiException>(() => alice.Admin.ListUsersAsync());

        Assert.Equal(403, refused.Status);
        Assert.Equal(0, alice.Unauthorized.Calls);
    }

    [Fact]
    public async Task A_signed_out_caller_gets_401_and_is_sent_to_sign_in()
    {
        using var http = app.CreateClient();
        var anonymous = await ClientForAsync(http);

        var refused = await Assert.ThrowsAsync<ApiException>(() => anonymous.Admin.ListUsersAsync());

        Assert.Equal(401, refused.Status);
        Assert.Equal(1, anonymous.Unauthorized.Calls);
    }
}
