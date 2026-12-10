using JNotes.Core;
using JNotes.Core.Data;
using JNotes.Core.Storage;
using JNotes.Core.Users;
using JNotes.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.Tests.Users;

public class UserManagementServiceTests : IAsyncLifetime
{
    private readonly string _rootDir = Path.Combine(Path.GetTempPath(), "jnotes-tests-" + Guid.NewGuid());
    private string _notesFolder = "";
    private TestPostgresDatabase _database = null!;
    private ServiceProvider _provider = null!;
    private IUserRepository _userRepository = null!;
    private IUserManagementService _userManagementService = null!;
    private INoteFileStore _fileStore = null!;

    public async Task InitializeAsync()
    {
        _notesFolder = Path.Combine(_rootDir, "notes");
        _database = await TestPostgresDatabase.CreateAsync();

        var services = new ServiceCollection();
        services.AddJNotesCore(new ConfigurationBuilder().Build());
        services.Configure<JNotesOptions>(o =>
        {
            o.NotesFolderPath = _notesFolder;
            o.PostgresConnectionString = _database.ConnectionString;
        });
        _provider = services.BuildServiceProvider();
        await _provider.MigrateJNotesDatabaseAsync();

        _userRepository = _provider.GetRequiredService<IUserRepository>();
        _userManagementService = _provider.GetRequiredService<IUserManagementService>();
        _fileStore = _provider.GetRequiredService<INoteFileStore>();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await _database.DisposeAsync();
        if (Directory.Exists(_rootDir))
        {
            Directory.Delete(_rootDir, recursive: true);
        }
    }

    [Fact]
    public async Task ResetPasswordAsync_sets_the_password_and_rotates_the_target_stamp()
    {
        var admin = await _userRepository.CreateUserAsync("admin", UserRole.Admin, null, "password123");
        var target = await _userRepository.CreateUserAsync("target", UserRole.Member, null, "password123");

        await _userManagementService.ResetPasswordAsync(target.Id, admin.Id, "a-reset-password");

        Assert.NotNull(await _userRepository.VerifyPasswordAsync("target", "a-reset-password"));
        Assert.Null(await _userRepository.VerifyPasswordAsync("target", "password123"));
        Assert.NotEqual(target.SecurityStamp, (await _userRepository.GetUserByIdAsync(target.Id))!.SecurityStamp);
        Assert.Equal(admin.SecurityStamp, (await _userRepository.GetUserByIdAsync(admin.Id))!.SecurityStamp);
    }

    [Fact]
    public async Task ResetPasswordAsync_clears_the_targets_failed_password_attempts()
    {
        var admin = await _userRepository.CreateUserAsync("admin", UserRole.Admin, null, "password123");
        var target = await _userRepository.CreateUserAsync("locked-out", UserRole.Member, null, "password123");
        var verifier = _provider.GetRequiredService<IPasswordVerifier>();
        for (var i = 0; i < 10; i++)
        {
            Assert.Null(await verifier.VerifyAsync("Locked-Out", "wrong-password", null));
        }

        await Assert.ThrowsAsync<TooManyAttemptsException>(() => verifier.VerifyAsync("locked-out", "password123", null));

        await _userManagementService.ResetPasswordAsync(target.Id, admin.Id, "a-reset-password");

        Assert.NotNull(await verifier.VerifyAsync("locked-out", "a-reset-password", null));
    }

    [Fact]
    public async Task ResetPasswordAsync_refuses_a_member()
    {
        var member = await _userRepository.CreateUserAsync("member", UserRole.Member, null, "password123");
        var target = await _userRepository.CreateUserAsync("target", UserRole.Member, null, "password123");

        await Assert.ThrowsAsync<AdminRequiredException>(
            () => _userManagementService.ResetPasswordAsync(target.Id, member.Id, "a-reset-password"));

        Assert.NotNull(await _userRepository.VerifyPasswordAsync("target", "password123"));
    }

    [Fact]
    public async Task ResetPasswordAsync_refuses_your_own_account()
    {
        var admin = await _userRepository.CreateUserAsync("admin", UserRole.Admin, null, "password123");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _userManagementService.ResetPasswordAsync(admin.Id, admin.Id, "a-reset-password"));

        Assert.NotNull(await _userRepository.VerifyPasswordAsync("admin", "password123"));
    }

    [Fact]
    public async Task ResetPasswordAsync_refuses_a_short_password()
    {
        var admin = await _userRepository.CreateUserAsync("admin", UserRole.Admin, null, "password123");
        var target = await _userRepository.CreateUserAsync("target", UserRole.Member, null, "password123");

        await Assert.ThrowsAsync<PasswordPolicyException>(
            () => _userManagementService.ResetPasswordAsync(target.Id, admin.Id, new string('x', PasswordRules.MinLength - 1)));

        Assert.NotNull(await _userRepository.VerifyPasswordAsync("target", "password123"));
    }

    private static Note NewNote() => new()
    {
        Id = Guid.NewGuid(),
        Title = "Test note",
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow,
        Body = "hello",
    };

    [Fact]
    public async Task DeleteUserAsync_moves_the_notes_folder_to_deleted_and_removes_the_account_row()
    {
        var admin = await _userRepository.CreateUserAsync("admin", UserRole.Admin, null, "password123");
        var member = await _userRepository.CreateUserAsync("member", UserRole.Member, null, "password123");
        var note = NewNote();
        await _fileStore.WriteAsync(member.Id, note);

        await _userManagementService.DeleteUserAsync(member.Id, admin.Id);

        Assert.Null(await _userRepository.GetUserByIdAsync(member.Id));
        Assert.False(Directory.Exists(Path.Combine(_notesFolder, member.Id.ToString())));
        Assert.True(File.Exists(Path.Combine(_notesFolder, "deleted", member.Id.ToString(), $"{note.Id}.md")));
    }

    [Fact]
    public async Task DeleteUserAsync_is_idempotent_when_the_folder_was_already_archived()
    {
        var admin = await _userRepository.CreateUserAsync("admin", UserRole.Admin, null, "password123");
        var member = await _userRepository.CreateUserAsync("member", UserRole.Member, null, "password123");
        await _fileStore.WriteAsync(member.Id, NewNote());

        // Simulates a retry after the DB-delete step failed on a first attempt: the file move
        // already happened, the account row is still there.
        await _fileStore.ArchiveUserFolderAsync(member.Id);

        await _userManagementService.DeleteUserAsync(member.Id, admin.Id);

        Assert.Null(await _userRepository.GetUserByIdAsync(member.Id));
    }

    [Fact]
    public async Task DeleteUserAsync_throws_CannotDeleteSelfException_and_leaves_the_account_untouched()
    {
        var admin = await _userRepository.CreateUserAsync("admin", UserRole.Admin, null, "password123");

        await Assert.ThrowsAsync<CannotDeleteSelfException>(
            () => _userManagementService.DeleteUserAsync(admin.Id, admin.Id));

        Assert.NotNull(await _userRepository.GetUserByIdAsync(admin.Id));
    }

    [Fact]
    public async Task DeleteUserAsync_refuses_a_member_requester_and_leaves_the_account_untouched()
    {
        var admin = await _userRepository.CreateUserAsync("admin", UserRole.Admin, null, "password123");
        var member = await _userRepository.CreateUserAsync("member", UserRole.Member, null, "password123");

        await Assert.ThrowsAsync<AdminRequiredException>(
            () => _userManagementService.DeleteUserAsync(admin.Id, member.Id));

        Assert.NotNull(await _userRepository.GetUserByIdAsync(admin.Id));
    }

    [Fact]
    public async Task DeleteUserAsync_refuses_deleting_the_last_admin()
    {
        var adminA = await _userRepository.CreateUserAsync("admin-a", UserRole.Admin, null, "password123");
        var adminB = await _userRepository.CreateUserAsync("admin-b", UserRole.Admin, null, "password123");
        // There is no role-changing UI, so demote B behind the services' backs: A is now the only admin.
        await UpdateRowAsync(adminB.Id, account => account.Role = UserRole.Member);

        await Assert.ThrowsAsync<AdminRequiredException>(
            () => _userManagementService.DeleteUserAsync(adminA.Id, adminB.Id));

        Assert.NotNull(await _userRepository.GetUserByIdAsync(adminA.Id));
    }

    [Fact]
    public async Task Two_admins_deleting_each_other_at_once_leave_one_admin()
    {
        var adminA = await _userRepository.CreateUserAsync("admin-a", UserRole.Admin, null, "password123");
        var adminB = await _userRepository.CreateUserAsync("admin-b", UserRole.Admin, null, "password123");

        var outcomes = await Task.WhenAll(
            Task.Run(() => Record.ExceptionAsync(() => _userManagementService.DeleteUserAsync(adminB.Id, adminA.Id))),
            Task.Run(() => Record.ExceptionAsync(() => _userManagementService.DeleteUserAsync(adminA.Id, adminB.Id))));

        var refusal = Assert.Single(outcomes, outcome => outcome is not null);
        Assert.True(refusal is AdminRequiredException or CannotDeleteLastAdminException, refusal!.ToString());
        Assert.Single(await _userRepository.GetAllUsersAsync(), u => u.Role == UserRole.Admin);
    }

    [Fact]
    public async Task UpdateProfileAsync_refuses_a_malformed_new_email()
    {
        var admin = await _userRepository.CreateUserAsync("admin", UserRole.Admin, "admin@example.com", "password123");

        await Assert.ThrowsAsync<InvalidEmailException>(
            () => _userManagementService.UpdateProfileAsync(admin.Id, admin.Id, "Ad", "Min", "not-an-email"));

        var reloaded = await _userRepository.GetUserByIdAsync(admin.Id);
        Assert.Equal("admin@example.com", reloaded!.Email);
        Assert.Null(reloaded.FirstName);
    }

    [Fact]
    public async Task UpdateProfileAsync_keeps_an_unchanged_email_even_if_it_is_malformed()
    {
        var member = await _userRepository.CreateUserAsync("member", UserRole.Member, null, "password123");
        await UpdateRowAsync(member.Id, account => account.Email = "legacy");

        await _userManagementService.UpdateProfileAsync(member.Id, member.Id, "Mem", "Ber", "legacy");

        var reloaded = await _userRepository.GetUserByIdAsync(member.Id);
        Assert.Equal(("Mem", "legacy"), (reloaded!.FirstName, reloaded.Email));
    }

    private async Task UpdateRowAsync(Guid userId, Action<UserAccount> change)
    {
        await using var db = await _provider.GetRequiredService<IDbContextFactory<JNotesDbContext>>().CreateDbContextAsync();
        var account = await db.Users.SingleAsync(u => u.Id == userId);
        change(account);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task DeleteUserAsync_allows_deleting_an_admin_when_another_admin_remains()
    {
        var adminA = await _userRepository.CreateUserAsync("admin-a", UserRole.Admin, null, "password123");
        var adminB = await _userRepository.CreateUserAsync("admin-b", UserRole.Admin, null, "password123");

        await _userManagementService.DeleteUserAsync(adminB.Id, adminA.Id);

        Assert.Null(await _userRepository.GetUserByIdAsync(adminB.Id));
    }

    [Fact]
    public async Task UpdateProfileAsync_lets_a_member_change_their_own_name()
    {
        var member = await _userRepository.CreateUserAsync("member", UserRole.Member, null, "password123");

        await _userManagementService.UpdateProfileAsync(member.Id, member.Id, "Mem", "Ber", null);

        var reloaded = await _userRepository.GetUserByIdAsync(member.Id);
        Assert.Equal("Mem", reloaded!.FirstName);
        Assert.Equal("Ber", reloaded.LastName);
    }

    [Fact]
    public async Task UpdateProfileAsync_refuses_a_member_changing_their_own_email()
    {
        var member = await _userRepository.CreateUserAsync("member", UserRole.Member, "member@example.com", "password123");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _userManagementService.UpdateProfileAsync(member.Id, member.Id, "Mem", null, "new@example.com"));

        var reloaded = await _userRepository.GetUserByIdAsync(member.Id);
        Assert.Equal("member@example.com", reloaded!.Email);
        Assert.Null(reloaded.FirstName); // the whole call is refused — nothing partially applied
    }

    [Fact]
    public async Task UpdateProfileAsync_refuses_a_member_passing_null_instead_of_clearing_their_email()
    {
        var member = await _userRepository.CreateUserAsync("member", UserRole.Member, "member@example.com", "password123");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _userManagementService.UpdateProfileAsync(member.Id, member.Id, "Mem", null, null));

        var reloaded = await _userRepository.GetUserByIdAsync(member.Id);
        Assert.Equal("member@example.com", reloaded!.Email);
        Assert.Null(reloaded.FirstName);
    }

    [Fact]
    public async Task UpdateProfileAsync_allows_a_member_saving_their_own_email_back_unchanged()
    {
        var member = await _userRepository.CreateUserAsync("member", UserRole.Member, "member@example.com", "password123");

        await _userManagementService.UpdateProfileAsync(member.Id, member.Id, "Mem", null, "member@example.com");

        var reloaded = await _userRepository.GetUserByIdAsync(member.Id);
        Assert.Equal("Mem", reloaded!.FirstName);
    }

    [Fact]
    public async Task UpdateProfileAsync_lets_an_admin_change_their_own_email()
    {
        var admin = await _userRepository.CreateUserAsync("admin", UserRole.Admin, "admin@example.com", "password123");

        await _userManagementService.UpdateProfileAsync(admin.Id, admin.Id, null, null, "new-admin@example.com");

        var reloaded = await _userRepository.GetUserByIdAsync(admin.Id);
        Assert.Equal("new-admin@example.com", reloaded!.Email);
    }

    [Fact]
    public async Task UpdateProfileAsync_lets_an_admin_edit_another_users_full_profile()
    {
        var admin = await _userRepository.CreateUserAsync("admin", UserRole.Admin, null, "password123");
        var member = await _userRepository.CreateUserAsync("member", UserRole.Member, null, "password123");

        await _userManagementService.UpdateProfileAsync(member.Id, admin.Id, "Mem", "Ber", "member@example.com");

        var reloaded = await _userRepository.GetUserByIdAsync(member.Id);
        Assert.Equal("Mem", reloaded!.FirstName);
        Assert.Equal("member@example.com", reloaded.Email);
    }

    [Fact]
    public async Task UpdateProfileAsync_refuses_a_member_editing_someone_elses_profile()
    {
        var memberA = await _userRepository.CreateUserAsync("member-a", UserRole.Member, null, "password123");
        var memberB = await _userRepository.CreateUserAsync("member-b", UserRole.Member, null, "password123");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _userManagementService.UpdateProfileAsync(memberB.Id, memberA.Id, "Hacked", null, null));

        Assert.Null((await _userRepository.GetUserByIdAsync(memberB.Id))!.FirstName);
    }
}
