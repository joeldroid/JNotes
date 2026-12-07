using JNotes.Core.Data;
namespace JNotes.Core.Agents;

/// <summary>An access token joined to the live account row it belongs to, as the authenticator needs it.</summary>
public sealed record ApiTokenWithUser(ApiToken Token, UserAccount User);

/// <summary>
/// The <c>ApiTokens</c> rows (PostgreSQL — see <see cref="PostgresApiTokenRepository"/>). Every method takes explicit ids,
/// like <c>INoteShareRepository</c>; <c>ApiTokenService</c> (implicit current user) and <c>ApiTokenAuthenticator</c>
/// (no current user at all) are the callers and do the authorisation, this is plain storage.
/// </summary>
public interface IApiTokenRepository
{
    /// <summary>
    /// Adds <paramref name="token"/> unless <paramref name="maxTokensPerUser"/> tokens of that user already exist
    /// (checked in the same statement). <c>false</c> when the limit stopped it.
    /// </summary>
    Task<bool> TryAddAsync(ApiToken token, int maxTokensPerUser, CancellationToken cancellationToken = default);

    /// <summary>The user's tokens, newest first.</summary>
    Task<IReadOnlyList<ApiToken>> ListForUserAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Deletes the user's own token; <c>false</c> if there is no such token of theirs (another user's id never matches).</summary>
    Task<bool> DeleteAsync(Guid userId, Guid tokenId, CancellationToken cancellationToken = default);

    /// <summary>Deletes every token of the user (an admin password reset).</summary>
    Task DeleteAllForUserAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>The token with this hash and its account, or <c>null</c>. One indexed query.</summary>
    Task<ApiTokenWithUser?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken = default);

    /// <summary>Records <paramref name="at"/> as the token's last use.</summary>
    Task SetLastUsedAsync(Guid tokenId, DateTimeOffset at, CancellationToken cancellationToken = default);
}
