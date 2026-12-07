using JNotes.Contracts.Notes;
using JNotes.Contracts.Sharing;
using JNotes.Contracts.Users;

namespace JNotes.Contracts.Api;

/// <summary>What <c>GET /api/session</c> tells the browser before anything else loads.</summary>
public sealed record SessionInfo(
    bool IsAuthenticated,
    Guid? UserId,
    string? Username,
    string? Role,
    string? AntiforgeryToken,
    string TimeZoneId,
    bool PdfExportEnabled,
    bool McpEnabled);

public sealed record CreateNoteRequest(string Title, IReadOnlyList<string> Tags, string Body);

public sealed record AutosaveNoteRequest(Note Note, NoteSaveScope Scope);

public sealed record ImageUploadResult(string FileName);

public sealed record SetShareRequest(NoteSharePermission Permission);

public sealed record UpdateProfileRequest(string? FirstName, string? LastName, string? Email);

public sealed record ChangePasswordRequest(string? CurrentPassword, string NewPassword);

public sealed record SetThemeRequest(ThemePreference Theme);

/// <summary>The error body of every failed <c>/api</c> call (ProblemDetails-shaped, plus a stable <see cref="Code"/>).</summary>
public sealed record ApiProblem(int Status, string? Title, string? Detail, string? Code);
