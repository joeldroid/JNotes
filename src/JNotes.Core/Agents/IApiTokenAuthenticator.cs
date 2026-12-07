using JNotes.Core.Data;

namespace JNotes.Core.Agents;

/// <summary>A secret that checked out: the live account, which token it was and what that token may do.</summary>
public sealed record ApiTokenAuthentication(UserAccount User, Guid TokenId, ApiTokenScope Scope);

/// <summary>
/// Turns a presented token secret into the account it acts as. Singleton, explicit ids: its caller (the bearer
/// authentication handler) has no current user. Nothing is cached — the token row and the account row are read on every
/// call, so a revoked token, a deleted user or a changed role takes effect on the next request.
/// </summary>
public interface IApiTokenAuthenticator
{
    /// <summary>The account and token for <paramref name="secret"/>, or <c>null</c> when it is unknown, malformed, revoked or expired.</summary>
    Task<ApiTokenAuthentication?> AuthenticateAsync(string? secret, CancellationToken cancellationToken = default);
}
