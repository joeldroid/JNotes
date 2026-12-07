namespace JNotes.Core.Agents;

/// <inheritdoc cref="IApiTokenAuthenticator"/>
public sealed class ApiTokenAuthenticator(IApiTokenRepository tokens, TimeProvider timeProvider) : IApiTokenAuthenticator
{
    /// <summary>A token's <c>LastUsedAt</c> is written at most this often, so a busy agent doesn't write on every call.</summary>
    public static readonly TimeSpan LastUsedGranularity = TimeSpan.FromMinutes(1);

    public async Task<ApiTokenAuthentication?> AuthenticateAsync(string? secret, CancellationToken cancellationToken = default)
    {
        if (!ApiTokenSecret.LooksLikeSecret(secret))
        {
            return null; // no database call for something that can't be one of ours
        }

        var found = await tokens.FindByHashAsync(ApiTokenSecret.Hash(secret!), cancellationToken);
        if (found is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        if (found.Token.ExpiresAt is { } expiresAt && expiresAt <= now)
        {
            return null;
        }

        if (found.Token.LastUsedAt is not { } lastUsed || now - lastUsed >= LastUsedGranularity)
        {
            await tokens.SetLastUsedAsync(found.Token.Id, now, cancellationToken);
        }

        return new ApiTokenAuthentication(found.User, found.Token.Id, found.Token.Scope);
    }
}
