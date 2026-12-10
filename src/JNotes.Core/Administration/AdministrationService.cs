using JNotes.Core.Data;
using JNotes.Core.Images;
using JNotes.Core.Indexing;
using JNotes.Core.Settings;
using JNotes.Core.Users;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace JNotes.Core.Administration;

/// <summary>
/// <inheritdoc cref="IAdministrationService"/>
/// The second of the two checks on every admin operation (the first is the <c>/api/admin</c> authorization policy): each
/// method reads the caller's live <c>Users</c> row before it reads, validates or changes anything, so a demoted or deleted
/// admin is refused however they got here. Log lines carry ids only — never a username, email, name, password or path.
/// </summary>
public sealed class AdministrationService : IAdministrationService
{
    private readonly ICurrentUserContext _currentUser;
    private readonly IUserRepository _users;
    private readonly IUserManagementService _userManagement;
    private readonly ISettingsService _settings;
    private readonly INoteIndexReconciler _reconciler;
    private readonly IImageCleanupService _imageCleanup;
    private readonly INoteService _notes;
    private readonly IOptions<OidcOptions> _oidc;
    private readonly IOptions<JNotesOptions> _options;
    private readonly ILogger<AdministrationService> _logger;

    public AdministrationService(
        ICurrentUserContext currentUser,
        IUserRepository users,
        IUserManagementService userManagement,
        ISettingsService settings,
        INoteIndexReconciler reconciler,
        IImageCleanupService imageCleanup,
        INoteService notes,
        IOptions<OidcOptions> oidc,
        IOptions<JNotesOptions> options,
        ILogger<AdministrationService> logger)
    {
        _currentUser = currentUser;
        _users = users;
        _userManagement = userManagement;
        _settings = settings;
        _reconciler = reconciler;
        _imageCleanup = imageCleanup;
        _notes = notes;
        _oidc = oidc;
        _options = options;
        _logger = logger;
    }

    public async Task<AdminOverview> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        await RequireAdminAsync(cancellationToken);

        var oidc = _oidc.Value;
        return new AdminOverview(
            await _settings.GetPasswordAuthEnabledAsync(cancellationToken),
            oidc.IsConfigured,
            // Never the client id or secret.
            oidc.IsConfigured ? oidc.Authority : null,
            await _settings.GetNotesFolderPathAsync(cancellationToken),
            await CountNotesAsync(cancellationToken),
            _options.Value.AutoIndexIntervalMinutes,
            await _settings.GetImageCleanupIntervalDaysAsync(cancellationToken),
            await _settings.GetImageCleanupLastRunUtcAsync(cancellationToken));
    }

    public async Task SetPasswordAuthEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        var me = await RequireAdminAsync(cancellationToken);

        // The lockout rule (OIDC must be configured to turn it off) stays in SettingsService.
        await _settings.SetPasswordAuthEnabledAsync(enabled, cancellationToken);
        _logger.LogInformation("Admin {AdminId} set password login to {Enabled}.", me.Id, enabled);
    }

    public async Task<AdminRescanResult> RescanMyNotesAsync(CancellationToken cancellationToken = default)
    {
        var me = await RequireAdminAsync(cancellationToken);

        ReconciliationResult result;
        try
        {
            result = await _reconciler.RescanAsync(me.Id, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The type only: the message may hold paths.
            _logger.LogWarning("Admin {AdminId} couldn't rescan their notes folder ({ExceptionType}).", me.Id, ex.GetType().Name);
            throw new NotesRescanFailedException();
        }

        _logger.LogInformation("Admin {AdminId} rescanned their notes folder.", me.Id);
        return new AdminRescanResult(result.Added, result.Updated, result.Removed, result.Errors, await CountNotesAsync(cancellationToken));
    }

    public async Task SetImageCleanupIntervalDaysAsync(int days, CancellationToken cancellationToken = default)
    {
        var me = await RequireAdminAsync(cancellationToken);
        if (!ImageCleanupSchedule.IsValidIntervalDays(days))
        {
            throw new AdminValidationException(
                $"Enter a whole number of days from {ImageCleanupSchedule.DisabledIntervalDays} to {ImageCleanupSchedule.MaxIntervalDays}.");
        }

        await _settings.SetImageCleanupIntervalDaysAsync(days, cancellationToken);
        _logger.LogInformation("Admin {AdminId} set the image cleanup interval to {Days} day(s).", me.Id, days);
    }

    public async Task<AdminImageCleanupResult> CleanUpImagesNowAsync(CancellationToken cancellationToken = default)
    {
        var me = await RequireAdminAsync(cancellationToken);

        try
        {
            var result = await _imageCleanup.CleanUpAllUsersAsync(ImageCleanupSchedule.MinImageAge, cancellationToken);
            _logger.LogInformation("Admin {AdminId} ran the image cleanup.", me.Id);
            return new AdminImageCleanupResult(
                result.UsersCleaned,
                result.UsersFailed,
                result.Deleted,
                result.BytesFreed,
                result.SkippedRecent,
                await _settings.GetImageCleanupLastRunUtcAsync(cancellationToken));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The type only: the message may hold paths.
            _logger.LogWarning("Manual image cleanup failed ({ExceptionType}).", ex.GetType().Name);
            throw new ImageCleanupFailedException();
        }
    }

    public async Task<IReadOnlyList<AdminUser>> ListUsersAsync(CancellationToken cancellationToken = default)
    {
        await RequireAdminAsync(cancellationToken);

        return [.. (await _users.GetAllUsersAsync(cancellationToken)).Select(ToAdminUser)];
    }

    public async Task<AdminUser> CreateUserAsync(string username, bool isAdmin, string? email, string? password, CancellationToken cancellationToken = default)
    {
        var me = await RequireAdminAsync(cancellationToken);

        username = (username ?? "").Trim();
        if (username.Length == 0)
        {
            throw new AdminValidationException("Enter a username.");
        }

        email = Clean(email);
        password = string.IsNullOrWhiteSpace(password) ? null : password;
        if (email is null && password is null)
        {
            throw new AdminValidationException("Set a password, an email (for OIDC), or both.");
        }

        if (password is not null && password.Length < PasswordRules.MinLength)
        {
            throw new PasswordPolicyException($"Password must be at least {PasswordRules.MinLength} characters.");
        }

        var user = await _users.CreateUserAsync(username, isAdmin ? UserRole.Admin : UserRole.Member, email, password, cancellationToken);
        _logger.LogInformation("Admin {AdminId} created user {UserId}.", me.Id, user.Id);
        return ToAdminUser(user);
    }

    public async Task UpdateUserProfileAsync(Guid userId, string? firstName, string? lastName, string? email, CancellationToken cancellationToken = default)
    {
        var me = await RequireAdminAsync(cancellationToken);
        await RequireUserAsync(userId, cancellationToken);

        await _userManagement.UpdateProfileAsync(userId, me.Id, Clean(firstName), Clean(lastName), Clean(email), cancellationToken);
        _logger.LogInformation("Admin {AdminId} updated the profile of user {UserId}.", me.Id, userId);
    }

    public async Task ResetUserPasswordAsync(Guid userId, string newPassword, CancellationToken cancellationToken = default)
    {
        var me = await RequireAdminAsync(cancellationToken);
        await RequireUserAsync(userId, cancellationToken);

        await _userManagement.ResetPasswordAsync(userId, me.Id, newPassword ?? "", cancellationToken);
        _logger.LogInformation("Admin {AdminId} reset the password of user {UserId}.", me.Id, userId);
    }

    public async Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var me = await RequireAdminAsync(cancellationToken);

        // A user who is already gone is a no-op, so a retried delete succeeds.
        try
        {
            await _userManagement.DeleteUserAsync(userId, me.Id, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder move failed. The type only: the message holds paths.
            _logger.LogWarning("Admin {AdminId} couldn't delete user {UserId} ({ExceptionType}).", me.Id, userId, ex.GetType().Name);
            throw new UserDeleteFailedException();
        }

        _logger.LogInformation("Admin {AdminId} deleted user {UserId}.", me.Id, userId);
    }

    private async Task<UserAccount> RequireAdminAsync(CancellationToken cancellationToken)
    {
        var me = await _users.GetUserByIdAsync(_currentUser.UserId, cancellationToken);
        if (me?.Role != UserRole.Admin)
        {
            throw new AdminRequiredException();
        }

        return me;
    }

    private async Task RequireUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (await _users.GetUserByIdAsync(userId, cancellationToken) is null)
        {
            throw new UserNotFoundException();
        }
    }

    // Own notes only: Storage and Index act on the admin's folder, which holds no note shared with them.
    private async Task<int> CountNotesAsync(CancellationToken cancellationToken) =>
        (await _notes.ListAsync(new NoteSearchQuery(Scope: NoteListScope.Own), cancellationToken)).Count;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static AdminUser ToAdminUser(UserAccount user) => new(
        user.Id,
        user.Username,
        user.FirstName,
        user.LastName,
        user.Email,
        user.Role == UserRole.Admin,
        user.PasswordHash is not null,
        user.OidcSubject is not null,
        user.CreatedAt);
}
