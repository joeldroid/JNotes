using JNotes.Core.Notes;

namespace JNotes.Core.Indexing;

/// <summary>
/// Thin CRUD over the note index (PostgreSQL — see <see cref="PostgresNoteIndexRepository"/>) — no
/// file I/O. <c>NoteService</c> and <c>NoteIndexReconciler</c> (explicit userId, no
/// current user) are the only callers; everything else goes through them.
/// </summary>
/// <remarks>
/// Every method takes an explicit <c>userId</c> (or, for <see cref="UpsertAsync"/>, reads it off
/// the given <see cref="NoteIndexEntry"/>) for the same reason as <c>INoteFileStore</c>: callers
/// need to address either "the current user" (<c>NoteService</c>) or an arbitrary given user
/// (<c>NoteIndexReconciler</c>), so one explicit parameter serves both.
/// </remarks>
public interface INoteIndexRepository
{
    /// <summary>
    /// <paramref name="userId"/>'s own notes plus (per <see cref="NoteSearchQuery.Scope"/>) the notes other users have
    /// shared with them (or only one of the two: <see cref="NoteListScope.Own"/>/<see cref="NoteListScope.SharedWithMe"/>), newest first
    /// (ties by id; <see cref="NoteSearchQuery.Offset"/> rows skipped, then at most <see cref="NoteSearchQuery.Limit"/> rows when set).
    /// Shared rows carry <see cref="NoteSummary.SharedWithMe"/>; own rows carry
    /// <see cref="NoteSummary.OutgoingShareCount"/>.
    /// </summary>
    Task<IReadOnlyList<NoteSummary>> SearchAsync(Guid userId, NoteSearchQuery query, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetDistinctTagsAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Inserts or fully replaces the index row and tag set for <paramref name="entry"/>.Id, using <paramref name="entry"/>.UserId.</summary>
    Task UpsertAsync(NoteIndexEntry entry, IReadOnlyList<string> tags, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates only Body and UpdatedAt of an existing row — the cheap index write for a body-only save. Title, type,
    /// tag rows and <c>IndexedFileWriteTimeUtc</c> are untouched: leaving the mtime behind the file's means the
    /// reconciler still re-parses the note once, which heals any title/tag edit that rode along in the same save
    /// before its own <c>Metadata</c> save landed. No-ops if no row exists (the reconciler will index the note) or
    /// the row already has a newer <c>UpdatedAt</c>, so an out-of-order write can't roll back a newer indexed body.
    /// </summary>
    Task UpdateContentAsync(Guid userId, Guid noteId, string body, DateTimeOffset updatedAt, CancellationToken cancellationToken = default);

    /// <summary>No-ops if no row exists for <paramref name="noteId"/> owned by <paramref name="userId"/>.</summary>
    Task DeleteAsync(Guid userId, Guid noteId, CancellationToken cancellationToken = default);

    /// <summary>Every one of <paramref name="userId"/>'s indexed note ids and the file mtime each was last indexed at — the reconciler's "D" set.</summary>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetIndexedFileWriteTimesAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Case-insensitive contains match over <paramref name="userId"/>'s distinct tags; prefix matches first, then by note count / last use.</summary>
    Task<IReadOnlyList<string>> SuggestTagsAsync(Guid userId, string? term, IReadOnlyCollection<string> exclude, int limit, CancellationToken cancellationToken = default);

    /// <summary>Recomputes every NoteIndexUserTags row for <paramref name="userId"/> from NoteIndexTags/NoteIndexEntries.</summary>
    Task RebuildUserTagsAsync(Guid userId, CancellationToken cancellationToken = default);
}
