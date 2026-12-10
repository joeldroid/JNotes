using JNotes.Core.Data;
using JNotes.Core.Settings;
using JNotes.Core.Users;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.Tests.Integration;

/// <summary>
/// <see cref="IAdministrationService"/>: every method refuses anyone but a live Admin, and the rules that used to live in
/// the page's markup are enforced here.
/// </summary>
public class AdministrationServiceTests : IAsyncLifetime
{
    private const string Password = "password123";

    private CoreServicesFixture _fixture = null!;
    private Guid _adminId;

    private IAdministrationService Administration => _fixture.Scope.ServiceProvider.GetRequiredService<IAdministrationService>();

    private ISettingsService Settings => _fixture.Scope.ServiceProvider.GetRequiredService<ISettingsService>();

    public async Task InitializeAsync()
    {
        _fixture = await CoreServicesFixture.CreateAsync();
        _adminId = await _fixture.CreateUserAsync("admin", UserRole.Admin);
        _fixture.ActAs(_adminId);
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    [Theory]
    [InlineData(nameof(IAdministrationService.GetOverviewAsync))]
    [InlineData(nameof(IAdministrationService.SetPasswordAuthEnabledAsync))]
    [InlineData(nameof(IAdministrationService.RescanMyNotesAsync))]
    [InlineData(nameof(IAdministrationService.SetImageCleanupIntervalDaysAsync))]
    [InlineData(nameof(IAdministrationService.CleanUpImagesNowAsync))]
    [InlineData(nameof(IAdministrationService.ListUsersAsync))]
    [InlineData(nameof(IAdministrationService.CreateUserAsync))]
    [InlineData(nameof(IAdministrationService.UpdateUserProfileAsync))]
    [InlineData(nameof(IAdministrationService.ResetUserPasswordAsync))]
    [InlineData(nameof(IAdministrationService.DeleteUserAsync))]
    public async Task Every_method_refuses_a_member_and_a_deleted_admin(string method)
    {
        var users = (await _fixture.UserRepository.GetAllUsersAsync()).Count;

        // A member, then an account that no longer exists (an admin deleted since they signed in).
        foreach (var caller in new[] { _fixture.UserAId, Guid.NewGuid() })
        {
            _fixture.ActAs(caller);
            await Assert.ThrowsAsync<AdminRequiredException>(() => CallAsync(method, _fixture.UserBId));
        }

        var all = await _fixture.UserRepository.GetAllUsersAsync();
        Assert.Equal(users, all.Count);
        Assert.Null(Assert.Single(all, u => u.Id == _fixture.UserBId).FirstName);
        Assert.NotNull(await _fixture.UserRepository.VerifyPasswordAsync("user-b", Password));
        Assert.True(await Settings.GetPasswordAuthEnabledAsync());
        Assert.Equal(ImageCleanupSchedule.DefaultIntervalDays, await Settings.GetImageCleanupIntervalDaysAsync());
        Assert.Null(await Settings.GetImageCleanupLastRunUtcAsync());
    }

    private Task CallAsync(string method, Guid target) => method switch
    {
        nameof(IAdministrationService.GetOverviewAsync) => Administration.GetOverviewAsync(),
        nameof(IAdministrationService.SetPasswordAuthEnabledAsync) => Administration.SetPasswordAuthEnabledAsync(true),
        nameof(IAdministrationService.RescanMyNotesAsync) => Administration.RescanMyNotesAsync(),
        nameof(IAdministrationService.SetImageCleanupIntervalDaysAsync) => Administration.SetImageCleanupIntervalDaysAsync(30),
        nameof(IAdministrationService.CleanUpImagesNowAsync) => Administration.CleanUpImagesNowAsync(),
        nameof(IAdministrationService.ListUsersAsync) => Administration.ListUsersAsync(),
        nameof(IAdministrationService.CreateUserAsync) => Administration.CreateUserAsync("intruder", true, null, Password),
        nameof(IAdministrationService.UpdateUserProfileAsync) => Administration.UpdateUserProfileAsync(target, "Changed", null, null),
        nameof(IAdministrationService.ResetUserPasswordAsync) => Administration.ResetUserPasswordAsync(target, "a-new-password"),
        nameof(IAdministrationService.DeleteUserAsync) => Administration.DeleteUserAsync(target),
        _ => throw new ArgumentOutOfRangeException(nameof(method), method, null),
    };

    [Fact]
    public async Task The_overview_and_the_user_list_describe_the_installation()
    {
        var overview = await Administration.GetOverviewAsync();
        var users = await Administration.ListUsersAsync();

        Assert.Equal(_fixture.NotesFolder, overview.NotesFolderPath);
        Assert.False(overview.OidcConfigured);
        Assert.Null(overview.OidcAuthority);
        Assert.True(overview.PasswordAuthEnabled);
        var me = Assert.Single(users, u => u.Id == _adminId);
        Assert.True(me is { IsAdmin: true, HasPassword: true, HasOidc: false });
        Assert.False(Assert.Single(users, u => u.Id == _fixture.UserAId).IsAdmin);
    }

    [Fact]
    public async Task The_note_count_leaves_out_notes_shared_with_the_admin()
    {
        await _fixture.NoteService.CreateAsync("Mine", [], "x");
        _fixture.ActAsUserA();
        var theirs = await _fixture.NoteService.CreateAsync("Theirs", [], "x");
        await _fixture.NoteSharing.ShareAsync(theirs.Id, _adminId, NoteSharePermission.Read);
        _fixture.ActAs(_adminId);

        Assert.Equal(1, (await Administration.GetOverviewAsync()).IndexedNoteCount);
        Assert.Equal(1, (await Administration.RescanMyNotesAsync()).IndexedNoteCount);
    }

    [Fact]
    public async Task A_rescan_the_filesystem_refuses_answers_a_fixed_exception()
    {
        // A file where the admin's folder would go.
        Directory.CreateDirectory(_fixture.NotesFolder);
        await File.WriteAllTextAsync(Path.Combine(_fixture.NotesFolder, _adminId.ToString()), "in the way");

        await Assert.ThrowsAsync<NotesRescanFailedException>(() => Administration.RescanMyNotesAsync());
    }

    [Fact]
    public async Task Creating_a_user_enforces_every_rule()
    {
        await Assert.ThrowsAsync<AdminValidationException>(() => Administration.CreateUserAsync("   ", false, null, Password));
        await Assert.ThrowsAsync<AdminValidationException>(() => Administration.CreateUserAsync("nobody", false, " ", "  "));
        await Assert.ThrowsAsync<PasswordPolicyException>(() => Administration.CreateUserAsync("short", false, null, "seven77"));
        await Assert.ThrowsAsync<InvalidUsernameException>(() => Administration.CreateUserAsync("Upper", false, null, Password));
        await Assert.ThrowsAsync<DuplicateUsernameException>(() => Administration.CreateUserAsync("user-a", false, null, Password));
        Assert.Equal(3, (await Administration.ListUsersAsync()).Count);

        var created = await Administration.CreateUserAsync("  olivia  ", false, "  olivia@example.com  ", null);
        var admin = await Administration.CreateUserAsync("second-admin", true, null, Password);

        Assert.Equal(("olivia", "olivia@example.com", false, false), (created.Username, created.Email, created.IsAdmin, created.HasPassword));
        Assert.True(admin.IsAdmin);
        Assert.Equal(UserRole.Admin, (await _fixture.UserRepository.GetUserByIdAsync(admin.Id))!.Role);
    }

    [Fact]
    public async Task Settings_that_break_a_rule_are_refused_and_left_unchanged()
    {
        await Assert.ThrowsAsync<AdminValidationException>(() => Administration.SetImageCleanupIntervalDaysAsync(366));
        await Assert.ThrowsAsync<AdminValidationException>(() => Administration.SetImageCleanupIntervalDaysAsync(-1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Administration.SetPasswordAuthEnabledAsync(false));

        Assert.Equal(ImageCleanupSchedule.DefaultIntervalDays, await Settings.GetImageCleanupIntervalDaysAsync());
        Assert.True(await Settings.GetPasswordAuthEnabledAsync());
    }

    [Fact]
    public async Task Operations_on_users_check_the_target()
    {
        await Assert.ThrowsAsync<UserNotFoundException>(() => Administration.UpdateUserProfileAsync(Guid.NewGuid(), "a", "b", null));
        await Assert.ThrowsAsync<UserNotFoundException>(() => Administration.ResetUserPasswordAsync(Guid.NewGuid(), "a-new-password"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Administration.ResetUserPasswordAsync(_adminId, "a-new-password"));
        await Assert.ThrowsAsync<CannotDeleteSelfException>(() => Administration.DeleteUserAsync(_adminId));
        await Administration.DeleteUserAsync(Guid.NewGuid()); // already gone: a no-op

        await Administration.UpdateUserProfileAsync(_fixture.UserBId, "  Bea  ", "  ", null);
        var updated = await _fixture.UserRepository.GetUserByIdAsync(_fixture.UserBId);
        Assert.Equal(("Bea", null), (updated!.FirstName, updated.LastName));
    }

    [Fact]
    public async Task A_delete_whose_folder_move_fails_leaves_the_account()
    {
        // A file where the archived folder would go makes the move fail for real, on any platform.
        Directory.CreateDirectory(Path.Combine(_fixture.NotesFolder, _fixture.UserBId.ToString()));
        Directory.CreateDirectory(Path.Combine(_fixture.NotesFolder, "deleted"));
        await File.WriteAllTextAsync(Path.Combine(_fixture.NotesFolder, "deleted", _fixture.UserBId.ToString()), "in the way");

        await Assert.ThrowsAsync<UserDeleteFailedException>(() => Administration.DeleteUserAsync(_fixture.UserBId));

        Assert.NotNull(await _fixture.UserRepository.GetUserByIdAsync(_fixture.UserBId));
    }

    [Fact]
    public async Task Cleaning_up_images_records_when_it_ran()
    {
        var result = await Administration.CleanUpImagesNowAsync();

        Assert.NotNull(result.LastRunUtc);
        Assert.Equal(0, result.UsersFailed);
    }
}
