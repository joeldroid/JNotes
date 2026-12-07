namespace JNotes.Core.Data;

/// <summary>
/// A personal access token a user gave to their own agent. Only the SHA-256 of the secret is stored
/// (<see cref="TokenHash"/>); the secret itself exists only in the response that created it. NOT derived — it can't be
/// rebuilt from the markdown files, so it is deliberately not <c>NoteIndex*</c>, and deliberately no FK to the
/// truncatable index. Cascades with its account. Owned by <c>PostgresApiTokenRepository</c>.
/// </summary>
public sealed class ApiToken
{
    public required Guid Id { get; set; }

    public required Guid UserId { get; set; }

    public required string Name { get; set; }

    /// <summary>Lowercase hex SHA-256 of the secret (64 characters), unique.</summary>
    public required string TokenHash { get; set; }

    /// <summary>Stored as the enum's name, never its ordinal.</summary>
    public required ApiTokenScope Scope { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>Null means the token never expires.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }
}
