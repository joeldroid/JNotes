namespace JNotes.Contracts.Users;

/// <summary>What Administration shows besides the user table. Admin-only: it carries the notes folder path and the OIDC authority.</summary>
public sealed record AdminOverview(
    bool PasswordAuthEnabled,
    bool OidcConfigured,
    string? OidcAuthority,
    string NotesFolderPath,
    int IndexedNoteCount,
    int AutoIndexIntervalMinutes,
    int ImageCleanupIntervalDays,
    DateTimeOffset? ImageCleanupLastRunUtc);

/// <summary>A row of the user table. Deliberately no password hash, security stamp or OIDC subject.</summary>
public sealed record AdminUser(
    Guid Id,
    string Username,
    string? FirstName,
    string? LastName,
    string? Email,
    bool IsAdmin,
    bool HasPassword,
    bool HasOidc,
    DateTimeOffset CreatedAt);

/// <summary>The outcome of "Rescan now" on the admin's own notes.</summary>
public sealed record AdminRescanResult(int Added, int Updated, int Removed, IReadOnlyList<string> Errors, int IndexedNoteCount);

/// <summary>The outcome of "Clean up now" over every user's images.</summary>
public sealed record AdminImageCleanupResult(
    int UsersCleaned,
    int UsersFailed,
    int Deleted,
    long BytesFreed,
    int SkippedRecent,
    DateTimeOffset? LastRunUtc);
