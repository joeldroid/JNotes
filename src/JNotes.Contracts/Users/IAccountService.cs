namespace JNotes.Contracts.Users;

/// <summary>
/// The signed-in user's own account (implicit current user, like <c>INoteService</c>): profile and password.
/// Administration of <i>other</i> users is not part of this interface.
/// </summary>
public interface IAccountService
{
    /// <summary>The current user's account, or <c>null</c> if it no longer exists.</summary>
    Task<MyAccount?> GetMyAccountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the current user's first/last name and email. A Member may not change their email (passing the
    /// current value back is fine).
    /// </summary>
    /// <exception cref="InvalidOperationException">A Member tried to change their email.</exception>
    /// <exception cref="DuplicateEmailException">The email is linked to another account.</exception>
    /// <exception cref="InvalidEmailException">The email isn't a valid address.</exception>
    Task UpdateMyProfileAsync(string? firstName, string? lastName, string? email, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the current user's password. <paramref name="currentPassword"/> is verified when the account already has a
    /// password; an OIDC-only account (no password yet) may pass <c>null</c>.
    /// </summary>
    /// <exception cref="PasswordPolicyException">The new password is shorter than <see cref="PasswordRules.MinLength"/>.</exception>
    /// <exception cref="IncorrectPasswordException">The current password is wrong.</exception>
    /// <exception cref="ReauthenticationRequiredException">
    /// The account has no password and did not sign in within RecentAuthentication.MaxAge (10 minutes).
    /// </exception>
    Task ChangeMyPasswordAsync(string? currentPassword, string newPassword, CancellationToken cancellationToken = default);

    /// <summary>Stores the current user's colour theme choice.</summary>
    Task SetMyThemeAsync(ThemePreference theme, CancellationToken cancellationToken = default);
}
