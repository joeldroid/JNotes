namespace JNotes.Core.Users;

/// <summary>How recent a sign-in must be for a sensitive step (an OIDC-only account setting its first password).</summary>
public static class RecentAuthentication
{
    /// <summary>Enough for an IdP prompt plus typing a password, short enough that a cookie stolen later is useless.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    public static bool IsFresh(DateTimeOffset? authenticatedAt, DateTimeOffset now) =>
        authenticatedAt is { } at && at <= now + TimeSpan.FromMinutes(1) && now - at <= MaxAge;
}
