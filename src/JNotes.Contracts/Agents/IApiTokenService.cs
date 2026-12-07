namespace JNotes.Contracts.Agents;

/// <summary>
/// The signed-in user's own access tokens (implicit current user, like <c>IAccountService</c>). Listing and revoking
/// touch only the caller's tokens: another user's token id behaves as if it didn't exist.
/// </summary>
public interface IApiTokenService
{
    /// <summary>The caller's tokens, newest first.</summary>
    Task<IReadOnlyList<ApiTokenInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a token and returns its secret, which is never available again. Needs proof it is really the account
    /// owner: the current password, or a recent sign-in for an account without a password.
    /// </summary>
    /// <param name="expiresInDays">Days until the token stops working, or <c>null</c> for never.</param>
    /// <exception cref="ApiTokenValidationException">A blank or too long name, an unknown scope, a bad expiry, or the per-user limit.</exception>
    /// <exception cref="IncorrectPasswordException">The current password is wrong.</exception>
    /// <exception cref="ReauthenticationRequiredException">The account has no password and did not sign in recently.</exception>
    Task<CreatedApiToken> CreateAsync(string name, ApiTokenScope scope, int? expiresInDays, string? currentPassword, CancellationToken cancellationToken = default);

    /// <summary>Deletes the caller's token; <c>false</c> if there was no such token of theirs.</summary>
    Task<bool> RevokeAsync(Guid id, CancellationToken cancellationToken = default);
}
