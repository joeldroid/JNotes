namespace JNotes.Core.Notes;

/// <summary>What an agent write did: the note as it is now, and whether anything had to change (an idempotent repeat changes nothing).</summary>
public sealed record AgentWriteResult(Note Note, bool Changed);

/// <summary>
/// The narrow writes an AI agent (the MCP tools) may make, on the caller's <b>own</b> notes only (implicit current user, like
/// <c>INoteService</c>). Server-only, so not in Contracts: the browser has no such thing.
/// </summary>
/// <remarks>
/// Not <c>INoteService.AutosaveAsync</c>, which saves a whole in-memory note, last writer wins. Each modification here reads the
/// raw file, refuses one that is not in the canonical format (<see cref="Serialization.CanonicalNoteFormat"/>), changes the one
/// thing asked for and swaps the result in only if the file is still what was read (<c>ReplaceIfUnchangedAsync</c>), up to 3
/// tries, so it never rolls back a concurrent change. A note the caller doesn't own, shared with Edit permission or not, is
/// <see cref="NoteNotFoundException"/>: an agent reads untrusted text, so what it can write is bounded to the user's own notes.
/// </remarks>
/// <exception cref="NoteNotFoundException">The caller has no live note with that id in their own folder (trashed, foreign, shared or unknown).</exception>
/// <exception cref="NonCanonicalNoteException">The note's file isn't in the format JNotes writes; nothing was written.</exception>
/// <exception cref="AgentNoteValidationException">An input is empty, malformed or over an <see cref="AgentNoteLimits"/> cap.</exception>
/// <exception cref="IOException">The file kept changing, or was locked, across every attempt; nothing was written.</exception>
public interface IAgentNoteService
{
    /// <summary>A new note (nothing to merge). Tags are split, trimmed and de-duplicated like the editor's.</summary>
    Task<AgentWriteResult> CreateAsync(string title, IReadOnlyList<string> tags, string body, CancellationToken cancellationToken = default);

    /// <summary>Adds tags the note doesn't already carry (compared case-insensitively). Adding only existing tags changes nothing.</summary>
    Task<AgentWriteResult> AddTagsAsync(Guid noteId, IReadOnlyList<string> tags, CancellationToken cancellationToken = default);

    /// <summary>Removes tags by exact (case-sensitive) match. Removing a tag the note lacks changes nothing.</summary>
    Task<AgentWriteResult> RemoveTagsAsync(Guid noteId, IReadOnlyList<string> tags, CancellationToken cancellationToken = default);

    Task<AgentWriteResult> SetTitleAsync(Guid noteId, string title, CancellationToken cancellationToken = default);

    /// <summary>Adds <paramref name="text"/> to the end of the body, as a new paragraph.</summary>
    Task<AgentWriteResult> AppendAsync(Guid noteId, string text, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the whole body, but only if the note's <c>UpdatedAt</c> is still <paramref name="expectedUpdatedAt"/> (compared at the
    /// index's microsecond resolution, so a value read from the index or the file both match).
    /// </summary>
    /// <exception cref="AgentNoteConflictException">The note changed since <paramref name="expectedUpdatedAt"/>.</exception>
    Task<AgentWriteResult> ReplaceBodyAsync(Guid noteId, string body, DateTimeOffset expectedUpdatedAt, CancellationToken cancellationToken = default);
}
