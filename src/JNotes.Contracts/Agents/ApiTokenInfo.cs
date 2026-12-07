namespace JNotes.Contracts.Agents;

/// <summary>One access token as its owner sees it in the list. Never carries the secret or its hash.</summary>
public sealed record ApiTokenInfo(
    Guid Id,
    string Name,
    ApiTokenScope Scope,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? ExpiresAt);

/// <summary>A token just created: the only time <see cref="Secret"/> exists anywhere outside the agent's own configuration.</summary>
public sealed record CreatedApiToken(ApiTokenInfo Token, string Secret);
