using System.Net;
using System.Text.Json;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;
using JNotes.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.ApiTests;

/// <summary>
/// The <c>/api/admin</c> endpoints. Anything that mutates uses a throwaway user, and the two global settings are restored in
/// <c>finally</c>, because the fixture's database is shared.
/// </summary>
[Collection(ApiCollection.Name)]
public class AdminApiTests(ApiAppFixture app)
{
    private const string Password = "a-long-enough-password";

    private Task<ApiTestClient> AdminAsync() => ApiTestClient.SignInAsync(app, app.Admin);

    private static string UniqueName() => "adm" + Guid.NewGuid().ToString("N")[..12];

    private static async Task<AdminOverview> OverviewAsync(ApiTestClient client) =>
        await ApiTestClient.ReadAsync<AdminOverview>(await client.GetAsync("/api/admin/overview"));

    private static async Task<List<AdminUser>> UsersAsync(ApiTestClient client) =>
        await ApiTestClient.ReadAsync<List<AdminUser>>(await client.GetAsync("/api/admin/users"));

    private static Task<HttpResponseMessage> CreateAsync(ApiTestClient client, string username, bool isAdmin, string? email, string? password) =>
        client.SendJsonAsync(HttpMethod.Post, "/api/admin/users", new CreateUserRequest(username, isAdmin, email, password));

    private static Task<HttpResponseMessage> EditAsync(ApiTestClient client, Guid id, string? first, string? last, string? email) =>
        client.SendJsonAsync(HttpMethod.Put, $"/api/admin/users/{id}/profile", new UpdateProfileRequest(first, last, email));

    private static Task<HttpResponseMessage> ResetAsync(ApiTestClient client, Guid id, string password) =>
        client.SendJsonAsync(HttpMethod.Post, $"/api/admin/users/{id}/password", new ResetPasswordRequest(password));

    private static Task<HttpResponseMessage> DeleteAsync(ApiTestClient client, Guid id) =>
        client.SendAsync(HttpMethod.Delete, $"/api/admin/users/{id}");

    private async Task SetRoleAsync(Guid userId, UserRole role)
    {
        await using var db = await app.Services.GetRequiredService<IDbContextFactory<JNotesDbContext>>().CreateDbContextAsync();
        var account = await db.Users.SingleAsync(u => u.Id == userId);
        account.Role = role;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Overview_describes_the_installation()
    {
        var admin = await AdminAsync();

        var response = await admin.GetAsync("/api/admin/overview");
        var overview = await ApiTestClient.ReadAsync<AdminOverview>(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        Assert.NotEmpty(overview.NotesFolderPath);
        Assert.False(overview.OidcConfigured);
        Assert.Null(overview.OidcAuthority);
        Assert.True(overview.PasswordAuthEnabled);
        Assert.Equal(0, overview.AutoIndexIntervalMinutes);
    }

    [Fact]
    public async Task Users_are_listed_without_any_secret()
    {
        var admin = await AdminAsync();

        var response = await admin.GetAsync("/api/admin/users");
        var raw = await response.Content.ReadAsStringAsync();

        using var json = JsonDocument.Parse(raw);
        var names = json.RootElement.EnumerateArray().Select(u => u.GetProperty("username").GetString()).ToList();
        Assert.Contains("admin", names);
        Assert.Contains("alice", names);
        Assert.Contains("bob", names);
        foreach (var property in json.RootElement.EnumerateArray().SelectMany(u => u.EnumerateObject()))
        {
            Assert.DoesNotContain(
                property.Name.ToLowerInvariant(), new[] { "passwordhash", "securitystamp", "oidcsubject" });
        }
    }

    [Fact]
    public async Task A_created_user_can_sign_in()
    {
        var admin = await AdminAsync();
        var name = UniqueName();

        var created = await ApiTestClient.ReadAsync<AdminUser>(await CreateAsync(admin, name, false, null, Password));

        Assert.Equal(name, created.Username);
        Assert.False(created.IsAdmin);
        Assert.True(created.HasPassword);
        Assert.False(created.HasOidc);
        var client = await ApiTestClient.SignInAsync(app, new ApiUser(created.Id, name, Password));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/notes")).StatusCode);
    }

    [Fact]
    public async Task Creating_a_user_reports_each_broken_rule()
    {
        var admin = await AdminAsync();
        var before = (await UsersAsync(admin)).Count;

        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.Conflict, ApiErrorCodes.DuplicateUsername, await CreateAsync(admin, "alice", false, null, Password));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.BadRequest, ApiErrorCodes.InvalidUsername, await CreateAsync(admin, "Upper", false, null, Password));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.BadRequest, ApiErrorCodes.InvalidEmail, await CreateAsync(admin, UniqueName(), false, "nope", Password));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.BadRequest, ApiErrorCodes.Validation, await CreateAsync(admin, UniqueName(), false, null, null));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.BadRequest, ApiErrorCodes.Validation, await CreateAsync(admin, "  ", false, null, Password));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.BadRequest, ApiErrorCodes.PasswordPolicy, await CreateAsync(admin, UniqueName(), false, null, "seven77"));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.Conflict, ApiErrorCodes.DuplicateEmail, await CreateAsync(admin, UniqueName(), false, "admin@example.com", Password));

        Assert.Equal(before, (await UsersAsync(admin)).Count);
    }

    [Fact]
    public async Task An_admin_edits_another_users_profile()
    {
        var admin = await AdminAsync();
        var user = await app.CreateThrowawayUserAsync();
        var email = $"{user.Username}@example.com";

        var response = await EditAsync(admin, user.Id, "First", "Last", email);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var row = Assert.Single(await UsersAsync(admin), u => u.Id == user.Id);
        Assert.Equal(("First", "Last", email), (row.FirstName, row.LastName, row.Email));

        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.NotFound, ApiErrorCodes.UserNotFound, await EditAsync(admin, Guid.NewGuid(), "a", "b", null));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.Conflict, ApiErrorCodes.DuplicateEmail, await EditAsync(admin, user.Id, null, null, "admin@example.com"));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.BadRequest, ApiErrorCodes.InvalidEmail, await EditAsync(admin, user.Id, null, null, "nope"));
        Assert.Equal(email, Assert.Single(await UsersAsync(admin), u => u.Id == user.Id).Email);
    }

    [Fact]
    public async Task A_password_reset_signs_the_user_out_and_the_new_password_works()
    {
        var admin = await AdminAsync();
        var user = await app.CreateThrowawayUserAsync();
        var target = await ApiTestClient.SignInAsync(app, user);

        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.BadRequest, ApiErrorCodes.InvalidOperation, await ResetAsync(admin, app.Admin.Id, Password));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.BadRequest, ApiErrorCodes.PasswordPolicy, await ResetAsync(admin, user.Id, "seven77"));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.NotFound, ApiErrorCodes.UserNotFound, await ResetAsync(admin, Guid.NewGuid(), Password));
        Assert.Equal(HttpStatusCode.OK, (await target.GetAsync("/api/notes")).StatusCode);

        var response = await ResetAsync(admin, user.Id, Password);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await target.GetAsync("/api/notes")).StatusCode);
        await ApiTestClient.SignInAsync(app, user with { Password = Password });
    }

    [Fact]
    public async Task Deleting_a_member_signs_them_out_and_can_be_repeated()
    {
        var admin = await AdminAsync();
        var user = await app.CreateThrowawayUserAsync();
        var target = await ApiTestClient.SignInAsync(app, user);

        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.BadRequest, ApiErrorCodes.CannotDeleteSelf, await DeleteAsync(admin, app.Admin.Id));

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(admin, user.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await target.GetAsync("/api/notes")).StatusCode);
        Assert.DoesNotContain(await UsersAsync(admin), u => u.Id == user.Id);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(admin, user.Id)).StatusCode);
    }

    [Fact]
    public async Task Another_admin_can_be_deleted()
    {
        var admin = await AdminAsync();
        var other = await app.CreateThrowawayUserAsync(UserRole.Admin);

        var response = await DeleteAsync(admin, other.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.DoesNotContain(await UsersAsync(admin), u => u.Id == other.Id);
    }

    [Fact]
    public async Task Password_login_cannot_be_turned_off_without_oidc()
    {
        var admin = await AdminAsync();
        try
        {
            var response = await admin.SendJsonAsync(HttpMethod.Put, "/api/admin/security/password-auth", new SetPasswordAuthRequest(false));

            await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.InvalidOperation, response);
            Assert.True((await OverviewAsync(admin)).PasswordAuthEnabled);
        }
        finally
        {
            await admin.SendJsonAsync(HttpMethod.Put, "/api/admin/security/password-auth", new SetPasswordAuthRequest(true));
        }
    }

    [Fact]
    public async Task The_image_cleanup_interval_is_validated_and_stored()
    {
        var admin = await AdminAsync();
        Task<HttpResponseMessage> SetAsync(int days) => admin.SendJsonAsync(
            HttpMethod.Put, "/api/admin/images/cleanup-interval", new SetImageCleanupIntervalRequest(days));
        try
        {
            await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Validation, await SetAsync(366));

            Assert.Equal(HttpStatusCode.NoContent, (await SetAsync(14)).StatusCode);
            Assert.Equal(14, (await OverviewAsync(admin)).ImageCleanupIntervalDays);
        }
        finally
        {
            await SetAsync(7);
        }
    }

    [Fact]
    public async Task Rescan_and_clean_up_report_what_they_did()
    {
        var admin = await AdminAsync();

        var rescan = await ApiTestClient.ReadAsync<AdminRescanResult>(await admin.SendAsync(HttpMethod.Post, "/api/admin/index/rescan"));
        var cleanup = await ApiTestClient.ReadAsync<AdminImageCleanupResult>(
            await admin.SendAsync(HttpMethod.Post, "/api/admin/images/cleanup"));

        Assert.True(rescan is { Added: >= 0, Updated: >= 0, Removed: >= 0, IndexedNoteCount: >= 0 });
        Assert.NotNull(cleanup.LastRunUtc);
        Assert.Equal(cleanup.LastRunUtc, (await OverviewAsync(admin)).ImageCleanupLastRunUtc);
    }

    [Fact]
    public async Task A_demoted_admins_next_call_is_401()
    {
        var demoted = await app.CreateThrowawayUserAsync(UserRole.Admin);
        var client = await ApiTestClient.SignInAsync(app, demoted);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/users")).StatusCode);

        await SetRoleAsync(demoted.Id, UserRole.Member);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/users")).StatusCode);
    }

    [Fact]
    public async Task A_promoted_members_old_cookie_is_401()
    {
        var promoted = await app.CreateThrowawayUserAsync();
        var client = await ApiTestClient.SignInAsync(app, promoted);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/users")).StatusCode);

        await SetRoleAsync(promoted.Id, UserRole.Admin);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/users")).StatusCode);
    }

    [Fact]
    public async Task A_failed_delete_answers_a_fixed_message_and_logs_no_path()
    {
        var admin = await AdminAsync();
        var other = await app.CreateThrowawayUserAsync();
        Directory.CreateDirectory(Path.Combine(app.NotesPath, other.Id.ToString()));
        Directory.CreateDirectory(Path.Combine(app.NotesPath, "deleted"));
        await File.WriteAllTextAsync(Path.Combine(app.NotesPath, "deleted", other.Id.ToString()), "in the way");
        var mark = app.Logs.Records.Count;

        var response = await DeleteAsync(admin, other.Id);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains(ApiErrorCodes.UserDeleteFailed, body, StringComparison.Ordinal);
        Assert.DoesNotContain(app.NotesPath, body, StringComparison.OrdinalIgnoreCase);
        var records = app.Logs.Records.Skip(mark).Select(r => r.Message).ToList();
        Assert.Contains(records, m => m.Contains($"couldn't delete user {other.Id}", StringComparison.Ordinal));
        Assert.DoesNotContain(records, m => m.Contains(app.NotesPath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_failed_rescan_answers_a_fixed_message_and_logs_no_path()
    {
        var user = await app.CreateThrowawayUserAsync(UserRole.Admin);
        var admin = await ApiTestClient.SignInAsync(app, user);
        var inTheWay = Path.Combine(app.NotesPath, user.Id.ToString());
        await File.WriteAllTextAsync(inTheWay, "in the way");
        try
        {
            var mark = app.Logs.Records.Count;

            var response = await admin.SendAsync(HttpMethod.Post, "/api/admin/index/rescan");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains(ApiErrorCodes.RescanFailed, body, StringComparison.Ordinal);
            Assert.DoesNotContain(app.NotesPath, body, StringComparison.OrdinalIgnoreCase);
            var records = app.Logs.Records.Skip(mark).Select(r => r.Message).ToList();
            Assert.Contains(records, m => m.Contains("couldn't rescan", StringComparison.Ordinal));
            Assert.DoesNotContain(records, m => m.Contains(app.NotesPath, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            // The database and folder are shared: other passes over every user must not trip on this one.
            File.Delete(inTheWay);
        }
    }

    [Fact]
    public async Task Admin_actions_log_ids_only()
    {
        var admin = await AdminAsync();
        var other = await app.CreateThrowawayUserAsync();
        var name = UniqueName();
        var email = $"{name}@sentinel.example";
        var created = "pw-sentinel-" + Guid.NewGuid().ToString("N");
        var reset = "pw-sentinel-" + Guid.NewGuid().ToString("N");
        var mark = app.Logs.Records.Count;

        var user = await ApiTestClient.ReadAsync<AdminUser>(await CreateAsync(admin, name, false, email, created));
        Assert.Equal(HttpStatusCode.NoContent, (await EditAsync(admin, user.Id, "Sentinelfirst", "Sentinellast", email)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(admin, other.Id, reset)).StatusCode);
        await OverviewAsync(admin);
        await UsersAsync(admin);
        await admin.SendAsync(HttpMethod.Post, "/api/admin/index/rescan");
        await admin.SendAsync(HttpMethod.Post, "/api/admin/images/cleanup");
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(admin, user.Id)).StatusCode);

        var records = app.Logs.Records.Skip(mark).Select(r => r.Message).ToList();
        // The audit lines are there, so the checks below are looking at a log that was captured.
        Assert.Contains(records, m => m.Contains($"created user {user.Id}", StringComparison.Ordinal));
        Assert.Contains(records, m => m.Contains($"deleted user {user.Id}", StringComparison.Ordinal));
        string[] secrets =
            [created, reset, name, email, other.Username, "Sentinelfirst", "Sentinellast", app.NotesPath];
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(records, m => m.Contains(secret, StringComparison.OrdinalIgnoreCase));
        }
    }
}
