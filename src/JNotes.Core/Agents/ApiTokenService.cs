using JNotes.Core.Data;
using JNotes.Core.Indexing;
using JNotes.Core.Users;

namespace JNotes.Core.Agents;

/// <inheritdoc cref="IApiTokenService"/>
public sealed class ApiTokenService(
    ICurrentUserContext currentUser,
    IApiTokenRepository tokens,
    IUserRepository userRepository,
    IPasswordVerifier passwordVerifier,
    TimeProvider timeProvider) : IApiTokenService
{
    public async Task<IReadOnlyList<ApiTokenInfo>> ListAsync(CancellationToken cancellationToken = default) =>
        (await tokens.ListForUserAsync(currentUser.UserId, cancellationToken)).Select(ToInfo).ToList();

    public async Task<CreatedApiToken> CreateAsync(string name, ApiTokenScope scope, int? expiresInDays, string? currentPassword, CancellationToken cancellationToken = default)
    {
        // Rule checks first: they say nothing about the account, so they may precede the proof.
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0)
        {
            throw new ApiTokenValidationException("Give the token a name.");
        }

        if (trimmed.Length > ApiTokenRules.MaxNameLength)
        {
            throw new ApiTokenValidationException($"The name can be at most {ApiTokenRules.MaxNameLength} characters.");
        }

        if (!Enum.IsDefined(scope))
        {
            throw new ApiTokenValidationException("Unknown token access.");
        }

        if (expiresInDays is < 1 or > ApiTokenRules.MaxExpiryDays)
        {
            throw new ApiTokenValidationException($"The expiry must be between 1 and {ApiTokenRules.MaxExpiryDays} days, or never.");
        }

        var me = currentUser.UserId;
        var user = await userRepository.GetUserByIdAsync(me, cancellationToken)
            ?? throw new InvalidOperationException("Your account no longer exists.");

        // A stolen cookie must not be able to mint a long-lived credential: same proof as setting a password.
        // PostgreSQL timestamptz keeps whole microseconds but the clock has 100 ns ticks on Linux, so round here:
        // otherwise the token returned by Create differs from the same token read back from the table.
        var now = IndexTimestamp.ToIndexResolution(timeProvider.GetUtcNow());
        if (user.PasswordHash is null)
        {
            // An OIDC-only account has no password to check, so it needs a recent real sign-in instead.
            if (!RecentAuthentication.IsFresh(currentUser.AuthenticatedAt, now))
            {
                throw new ReauthenticationRequiredException("Sign in again to create an access token.");
            }
        }
        else if (await passwordVerifier.VerifyAsync(user.Username, currentPassword ?? "", null, cancellationToken) is null)
        {
            throw new IncorrectPasswordException();
        }

        var secret = ApiTokenSecret.Generate();
        var token = new ApiToken
        {
            Id = Guid.NewGuid(),
            UserId = me,
            Name = trimmed,
            TokenHash = ApiTokenSecret.Hash(secret),
            Scope = scope,
            CreatedAt = now,
            ExpiresAt = expiresInDays is { } days ? now.AddDays(days) : null,
        };

        if (!await tokens.TryAddAsync(token, ApiTokenRules.MaxTokensPerUser, cancellationToken))
        {
            throw new ApiTokenValidationException($"You can have at most {ApiTokenRules.MaxTokensPerUser} access tokens. Revoke one first.");
        }

        return new CreatedApiToken(ToInfo(token), secret);
    }

    public Task<bool> RevokeAsync(Guid id, CancellationToken cancellationToken = default) =>
        tokens.DeleteAsync(currentUser.UserId, id, cancellationToken);

    private static ApiTokenInfo ToInfo(ApiToken token) =>
        new(token.Id, token.Name, token.Scope, token.CreatedAt, token.LastUsedAt, token.ExpiresAt);
}
