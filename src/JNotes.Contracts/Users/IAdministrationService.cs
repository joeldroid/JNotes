namespace JNotes.Contracts.Users;

/// <summary>
/// Administration for Admins only. Every method re-checks the caller's live account and throws
/// <see cref="AdminRequiredException"/> otherwise; implicit current user, like <see cref="IAccountService"/>.
/// </summary>
public interface IAdministrationService
{
    /// <summary>The security, storage, index and image-cleanup state.</summary>
    /// <exception cref="AdminRequiredException">The caller isn't an Admin.</exception>
    Task<AdminOverview> GetOverviewAsync(CancellationToken cancellationToken = default);

    /// <summary>Turns username/password sign-in on or off.</summary>
    /// <exception cref="AdminRequiredException">The caller isn't an Admin.</exception>
    /// <exception cref="InvalidOperationException">It can't be turned off, because OIDC isn't configured.</exception>
    Task SetPasswordAuthEnabledAsync(bool enabled, CancellationToken cancellationToken = default);

    /// <summary>Rescans the caller's own notes folder into the index.</summary>
    /// <exception cref="AdminRequiredException">The caller isn't an Admin.</exception>
    /// <exception cref="NotesRescanFailedException">The notes folder couldn't be read.</exception>
    Task<AdminRescanResult> RescanMyNotesAsync(CancellationToken cancellationToken = default);

    /// <summary>Stores how often unused images are cleaned up (0 turns it off).</summary>
    /// <exception cref="AdminRequiredException">The caller isn't an Admin.</exception>
    /// <exception cref="AdminValidationException">The number of days is out of range.</exception>
    Task SetImageCleanupIntervalDaysAsync(int days, CancellationToken cancellationToken = default);

    /// <summary>Removes every user's unused images now.</summary>
    /// <exception cref="AdminRequiredException">The caller isn't an Admin.</exception>
    /// <exception cref="ImageCleanupFailedException">The pass failed.</exception>
    Task<AdminImageCleanupResult> CleanUpImagesNowAsync(CancellationToken cancellationToken = default);

    /// <summary>Every account, oldest first.</summary>
    /// <exception cref="AdminRequiredException">The caller isn't an Admin.</exception>
    Task<IReadOnlyList<AdminUser>> ListUsersAsync(CancellationToken cancellationToken = default);

    /// <summary>Creates an account with a password, an email (for OIDC), or both.</summary>
    /// <exception cref="AdminRequiredException">The caller isn't an Admin.</exception>
    /// <exception cref="AdminValidationException">The username is blank, or there is neither a password nor an email.</exception>
    /// <exception cref="PasswordPolicyException">The password is shorter than <see cref="PasswordRules.MinLength"/>.</exception>
    /// <exception cref="InvalidUsernameException">The username isn't lowercase.</exception>
    /// <exception cref="InvalidEmailException">The email isn't a valid address.</exception>
    /// <exception cref="DuplicateUsernameException">The username is taken.</exception>
    /// <exception cref="DuplicateEmailException">The email is linked to another account.</exception>
    Task<AdminUser> CreateUserAsync(string username, bool isAdmin, string? email, string? password, CancellationToken cancellationToken = default);

    /// <summary>Edits any user's first/last name and email.</summary>
    /// <exception cref="AdminRequiredException">The caller isn't an Admin.</exception>
    /// <exception cref="UserNotFoundException">There is no such user.</exception>
    /// <exception cref="InvalidEmailException">The email changed and isn't a valid address.</exception>
    /// <exception cref="InvalidOperationException">Core refused the change.</exception>
    /// <exception cref="DuplicateEmailException">The email is linked to another account.</exception>
    Task UpdateUserProfileAsync(Guid userId, string? firstName, string? lastName, string? email, CancellationToken cancellationToken = default);

    /// <summary>Sets another user's password, signing them out everywhere and deleting their access tokens.</summary>
    /// <exception cref="AdminRequiredException">The caller isn't an Admin.</exception>
    /// <exception cref="UserNotFoundException">There is no such user.</exception>
    /// <exception cref="PasswordPolicyException">The password is shorter than <see cref="PasswordRules.MinLength"/>.</exception>
    /// <exception cref="InvalidOperationException">The caller targets their own account.</exception>
    Task ResetUserPasswordAsync(Guid userId, string newPassword, CancellationToken cancellationToken = default);

    /// <summary>Archives the user's notes folder and removes their account. A user who is already gone is a no-op.</summary>
    /// <exception cref="AdminRequiredException">The caller isn't an Admin.</exception>
    /// <exception cref="CannotDeleteSelfException">The caller targets their own account.</exception>
    /// <exception cref="CannotDeleteLastAdminException">The target is the only remaining Admin.</exception>
    /// <exception cref="UserDeleteFailedException">Their notes folder couldn't be archived; the account is unchanged.</exception>
    Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken = default);
}
