namespace JNotes.Web.Mcp;

/// <summary>One row of <c>search_notes</c> / <c>list_untagged_notes</c>: no body. The agent turns it into text, so it stays small.</summary>
/// <param name="Owned">False for a note another user shared with the caller (only returned with <c>includeShared</c>).</param>
/// <param name="SharedBy">The owner's display name for a shared note; null for the caller's own.</param>
public sealed record McpNoteItem(
    Guid Id,
    string Title,
    IReadOnlyList<string> Tags,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool Owned,
    string? SharedBy);

/// <summary>A page of notes, newest first. When <paramref name="HasMore"/>, ask again with <c>offset = </c><paramref name="NextOffset"/>.</summary>
public sealed record McpNotePage(IReadOnlyList<McpNoteItem> Notes, bool HasMore, int? NextOffset);

/// <summary>A note with its body (capped, see <see cref="NoteTools.MaxBodyCharacters"/>).</summary>
/// <param name="Access"><c>owner</c>, <c>edit</c> or <c>read</c>.</param>
/// <param name="Truncated">True when <paramref name="Body"/> is only the start of the note.</param>
/// <param name="TotalLength">The full body's length in characters.</param>
public sealed record McpNoteDetail(
    Guid Id,
    string Title,
    IReadOnlyList<string> Tags,
    string Body,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string Access,
    bool Owned,
    string? SharedBy,
    bool Truncated,
    int TotalLength);

/// <summary>The caller's own distinct tags, in ordinal order.</summary>
public sealed record McpTags(IReadOnlyList<string> Tags);

/// <summary>
/// What a write tool answers: the note as it is now. <paramref name="UpdatedAt"/> is the value to pass as <c>expectedUpdatedAt</c> to
/// a following <c>replace_note_body</c>; <paramref name="Changed"/> is false when the call was a no-op (a tag already there, the same title).
/// </summary>
public sealed record McpWriteResult(Guid Id, string Title, IReadOnlyList<string> Tags, DateTimeOffset UpdatedAt, bool Changed);
