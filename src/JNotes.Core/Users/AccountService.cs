using JNotes.Core.Settings;

namespace JNotes.Core.Users;

/// <inheritdoc cref="IAccountService"/>
public sealed class AccountService(
    ICurrentUserContext currentUser,
    IUserRepository userRepository,
    IUserManagementService userManagement,
    ISettingsService settings,
    IPasswordVerifier passwordVerifier,
    TimeProvider timeProvider) : IAccountService
{
    public async Task<MyAccount?> GetMyAccountAsync(CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetUserByIdAsync(currentUser.UserId, cancellationToken);
        if (user is null)
        {
            return null;
        }

        return new MyAccount(
            user.Id,
            user.Username,
            user.FirstName,
            user.LastName,
            user.Email,
            user.Role == Data.UserRole.Admin,
            user.PasswordHash is not null,
            user.FirstName is { Length: > 0 } firstName ? firstName : user.Username,
            UserInitials.Compute(user.FirstName, user.LastName, user.Username),
            user.PasswordHash is null && !IsRecentlyAuthenticated(),
            await settings.GetUserThemeAsync(user.Id, cancellationToken));
    }

    public Task SetMyThemeAsync(ThemePreference theme, CancellationToken cancellationToken = default) =>
        Enum.IsDefined(theme)
            ? settings.SetUserThemeAsync(currentUser.UserId, theme, cancellationToken)
            : throw new ArgumentOutOfRangeException(nameof(theme), theme, "Unknown theme.");

    public Task UpdateMyProfileAsync(string? firstName, string? lastName, string? email, CancellationToken cancellationToken = default)
    {
        var me = currentUser.UserId;
        return userManagement.UpdateProfileAsync(me, me, firstName, lastName, email, cancellationToken);
    }

    public async Task ChangeMyPasswordAsync(string? currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        if (newPassword is null || newPassword.Length < PasswordRules.MinLength)
        {
            throw new PasswordPolicyException($"New password must be at least {PasswordRules.MinLength} characters.");
        }

        var me = currentUser.UserId;
        var user = await userRepository.GetUserByIdAsync(me, cancellationToken)
            ?? throw new InvalidOperationException("Your account no longer exists.");

        if (user.PasswordHash is null)
        {
            // An OIDC-only account has no current password to check — this is then "set a password" rather
            // than "change" one. Without a current password to prove, require a recent real sign-in, so a
            // leaked long-lived cookie can't be turned into a permanent password.
            if (!IsRecentlyAuthenticated())
            {
                throw new ReauthenticationRequiredException();
            }
        }
        else if (await passwordVerifier.VerifyAsync(user.Username, currentPassword ?? "", null, cancellationToken) is null)
        {
            throw new IncorrectPasswordException();
        }

        await userRepository.SetPasswordAsync(me, newPassword, cancellationToken);
    }

    private bool IsRecentlyAuthenticated() =>
        RecentAuthentication.IsFresh(currentUser.AuthenticatedAt, timeProvider.GetUtcNow());
}
