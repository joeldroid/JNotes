using JNotes.Core.Indexing;
using JNotes.Core.Serialization;
using JNotes.Core.Storage;
using JNotes.Core.Users;

namespace JNotes.Core.Notes;

/// <inheritdoc cref="IAgentNoteService"/>
public sealed class AgentNoteService : IAgentNoteService
{
    // How often a write is retried when the file changed between its read and its compare-and-swap (as NoteService does for a recipient).
    private const int MaxReplaceAttempts = 3;

    private readonly INoteService _notes;
    private readonly INoteFileStore _fileStore;
    private readonly INoteIndexRepository _indexRepository;
    private readonly ICurrentUserContext _currentUser;
    private readonly INoteMarkdownSerializer _serializer;
    private readonly TimeProvider _time;

    public AgentNoteService(
        INoteService notes,
        INoteFileStore fileStore,
        INoteIndexRepository indexRepository,
        ICurrentUserContext currentUser,
        INoteMarkdownSerializer serializer,
        TimeProvider time)
    {
        _notes = notes;
        _fileStore = fileStore;
        _indexRepository = indexRepository;
        _currentUser = currentUser;
        _serializer = serializer;
        _time = time;
    }

    public async Task<AgentWriteResult> CreateAsync(string title, IReadOnlyList<string> tags, string body, CancellationToken cancellationToken = default)
    {
        var cleanTitle = ValidateTitle(title);
        var cleanTags = TagList.AddTags([], ValidateTags(tags, requireAny: false));
        RequireTagCount(cleanTags);
        var cleanBody = ValidateBody(body, allowEmpty: true, nameof(body));

        // A new file, nothing to merge: the ordinary create path (file first, then index).
        var note = await _notes.CreateAsync(cleanTitle, cleanTags, cleanBody, cancellationToken);
        return new AgentWriteResult(note, Changed: true);
    }

    public Task<AgentWriteResult> AddTagsAsync(Guid noteId, IReadOnlyList<string> tags, CancellationToken cancellationToken = default)
    {
        var toAdd = ValidateTags(tags, requireAny: true);
        return ModifyAsync(noteId, NoteSaveScope.Metadata, note =>
        {
            var updated = TagList.AddTags(note.Tags, toAdd);
            if (updated.Count == note.Tags.Count)
            {
                return false;
            }

            RequireTagCount(updated);
            note.Tags = updated;
            return true;
        }, cancellationToken);
    }

    public Task<AgentWriteResult> RemoveTagsAsync(Guid noteId, IReadOnlyList<string> tags, CancellationToken cancellationToken = default)
    {
        var toRemove = ValidateTags(tags, requireAny: true);
        return ModifyAsync(noteId, NoteSaveScope.Metadata, note =>
        {
            // Exact (ordinal) match, like removing a chip in the editor; every occurrence of a duplicated tag goes.
            var updated = note.Tags.Where(t => !toRemove.Contains(t, StringComparer.Ordinal)).ToList();
            if (updated.Count == note.Tags.Count)
            {
                return false;
            }

            note.Tags = updated;
            return true;
        }, cancellationToken);
    }

    public Task<AgentWriteResult> SetTitleAsync(Guid noteId, string title, CancellationToken cancellationToken = default)
    {
        var clean = ValidateTitle(title);
        return ModifyAsync(noteId, NoteSaveScope.Metadata, note =>
        {
            if (string.Equals(note.Title, clean, StringComparison.Ordinal))
            {
                return false;
            }

            note.Title = clean;
            return true;
        }, cancellationToken);
    }

    public Task<AgentWriteResult> AppendAsync(Guid noteId, string text, CancellationToken cancellationToken = default)
    {
        var clean = ValidateBody(text, allowEmpty: false, nameof(text));
        return ModifyAsync(noteId, NoteSaveScope.ContentOnly, note =>
        {
            var existing = note.Body;

            // A new paragraph: one blank line after what is there, and the file keeps ending in a newline.
            var separator = existing.Length == 0 || existing.EndsWith("\n\n", StringComparison.Ordinal) ? ""
                : existing.EndsWith('\n') ? "\n"
                : "\n\n";
            var combined = existing + separator + clean.TrimEnd('\n') + "\n";
            if (combined.Length > AgentNoteLimits.MaxNoteBodyLength)
            {
                throw new AgentNoteValidationException($"The note would grow past {AgentNoteLimits.MaxNoteBodyLength} characters.");
            }

            note.Body = combined;
            return true;
        }, cancellationToken);
    }

    public Task<AgentWriteResult> ReplaceBodyAsync(Guid noteId, string body, DateTimeOffset expectedUpdatedAt, CancellationToken cancellationToken = default)
    {
        var clean = ValidateBody(body, allowEmpty: false, nameof(body));
        var expected = IndexTimestamp.ToIndexResolution(expectedUpdatedAt);
        return ModifyAsync(noteId, NoteSaveScope.ContentOnly, note =>
        {
            // Both sides at the index's resolution: a value the agent got from the index (microseconds) must match a file written with
            // 100 ns ticks, and the other way round.
            if (IndexTimestamp.ToIndexResolution(note.UpdatedAt) != expected)
            {
                throw new AgentNoteConflictException();
            }

            // An agent is only ever shown the first MaxBodyLength characters, so replacing a longer note would drop the rest
            // without it having been read.
            if (note.Body.Length > AgentNoteLimits.MaxBodyLength)
            {
                throw new AgentNoteValidationException(
                    $"This note is longer than {AgentNoteLimits.MaxBodyLength} characters, so it can't be replaced; append to it or edit it in the app.");
            }

            if (string.Equals(note.Body, clean, StringComparison.Ordinal))
            {
                return false;
            }

            note.Body = clean;
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// Read, refuse a non-canonical file, apply <paramref name="apply"/> (which returns false when there is nothing to change),
    /// stamp <c>UpdatedAt</c>, swap in only if the file is unchanged, then bring the index up to date. Own folder only: a note that
    /// isn't there is <see cref="NoteNotFoundException"/>, shared or not. A change that raced us is retried against the new file.
    /// </summary>
    private async Task<AgentWriteResult> ModifyAsync(Guid noteId, NoteSaveScope scope, Func<Note, bool> apply, CancellationToken cancellationToken)
    {
        var ownerId = _currentUser.UserId;

        for (var attempt = 0; attempt < MaxReplaceAttempts; attempt++)
        {
            var raw = await _fileStore.ReadRawAsync(ownerId, noteId, cancellationToken);
            if (!CanonicalNoteFormat.TryRead(raw, _serializer, out var note) || note.Id != noteId)
            {
                throw new NonCanonicalNoteException();
            }

            var previousUpdatedAt = note.UpdatedAt;
            if (!apply(note))
            {
                return new AgentWriteResult(note, Changed: false);
            }

            note.UpdatedAt = NextUpdatedAt(previousUpdatedAt);
            if (await _fileStore.ReplaceIfUnchangedAsync(ownerId, noteId, raw, note, cancellationToken))
            {
                await IndexAsync(ownerId, note, scope, cancellationToken);
                return new AgentWriteResult(note, Changed: true);
            }
        }

        throw new IOException("The note changed while saving — try again.");
    }

    /// <summary>
    /// Now at the index's microsecond resolution (so the file, the index and what the agent reads back are the same value), and
    /// always later than <paramref name="previous"/>: two writes in the same microsecond (or a clock that stood still) must not
    /// leave an <c>expectedUpdatedAt</c> unable to tell them apart.
    /// </summary>
    private DateTimeOffset NextUpdatedAt(DateTimeOffset previous)
    {
        var now = IndexTimestamp.ToIndexResolution(_time.GetUtcNow());
        var floor = IndexTimestamp.ToIndexResolution(previous).AddTicks(IndexTimestamp.TicksPerMicrosecond);
        return now >= floor ? now : floor;
    }

    /// <summary>File first, then index (as everywhere): everything for a tag/title change, just Body/UpdatedAt for a body change.</summary>
    private async Task IndexAsync(Guid ownerId, Note note, NoteSaveScope scope, CancellationToken cancellationToken)
    {
        if (scope == NoteSaveScope.ContentOnly)
        {
            await _indexRepository.UpdateContentAsync(ownerId, note.Id, note.Body, note.UpdatedAt, cancellationToken);
            return;
        }

        var writeTimeUtc = await _fileStore.GetLastWriteTimeUtcAsync(ownerId, note.Id, cancellationToken);
        await _indexRepository.UpsertAsync(
            new NoteIndexEntry
            {
                Id = note.Id,
                UserId = ownerId,
                Title = note.Title,
                Body = note.Body,
                CreatedAt = note.CreatedAt,
                UpdatedAt = note.UpdatedAt,
                IndexedFileWriteTimeUtc = writeTimeUtc,
                FilePath = $"{ownerId}/{note.Id}.md",
            },
            note.Tags,
            cancellationToken);
    }

    // ---- input rules (user-facing messages that never repeat the input) ----

    private static string ValidateTitle(string? title)
    {
        var clean = title?.Trim() ?? "";
        if (clean.Length == 0)
        {
            throw new AgentNoteValidationException("The title must not be empty.");
        }

        if (clean.Length > AgentNoteLimits.MaxTitleLength)
        {
            throw new AgentNoteValidationException($"The title must be at most {AgentNoteLimits.MaxTitleLength} characters.");
        }

        if (clean.Any(HasNoPlaceInOneLine))
        {
            throw new AgentNoteValidationException("The title must be a single line without control characters.");
        }

        return clean;
    }

    /// <summary>The parsed tags (split on commas, trimmed, blanks dropped), each checked; duplicates are left for <see cref="TagList"/>.</summary>
    private static List<string> ValidateTags(IReadOnlyList<string>? tags, bool requireAny)
    {
        if (tags is { Count: > AgentNoteLimits.MaxTagsPerCall })
        {
            throw new AgentNoteValidationException($"At most {AgentNoteLimits.MaxTagsPerCall} tags per call.");
        }

        var parsed = (tags ?? []).Where(t => t is not null).SelectMany(TagList.ParseInput).ToList();
        if (parsed.Count > AgentNoteLimits.MaxTagsPerCall)
        {
            throw new AgentNoteValidationException($"At most {AgentNoteLimits.MaxTagsPerCall} tags per call.");
        }

        if (requireAny && parsed.Count == 0)
        {
            throw new AgentNoteValidationException("Provide at least one tag.");
        }

        foreach (var tag in parsed)
        {
            if (tag.Length > AgentNoteLimits.MaxTagLength)
            {
                throw new AgentNoteValidationException($"A tag must be at most {AgentNoteLimits.MaxTagLength} characters.");
            }

            if (tag.Any(HasNoPlaceInOneLine))
            {
                throw new AgentNoteValidationException("A tag must be a single line without control characters.");
            }

            if (TagTree.PathSegments(tag).Count == 0)
            {
                throw new AgentNoteValidationException("A tag must contain a name, not only slashes.");
            }
        }

        return parsed;
    }

    private static void RequireTagCount(IReadOnlyCollection<string> tags)
    {
        if (tags.Count > AgentNoteLimits.MaxTagsPerNote)
        {
            throw new AgentNoteValidationException($"A note may carry at most {AgentNoteLimits.MaxTagsPerNote} tags.");
        }
    }

    /// <summary>
    /// The body with line endings as the file stores them: CRLF and lone CR become LF (a CR in the file would make it non-canonical
    /// for the next write) and leading newlines go (the file format drops them on read).
    /// </summary>
    private static string ValidateBody(string? text, bool allowEmpty, string parameterName)
    {
        var clean = (text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimStart('\n');
        if (clean.Length > AgentNoteLimits.MaxBodyLength)
        {
            throw new AgentNoteValidationException($"The {parameterName} must be at most {AgentNoteLimits.MaxBodyLength} characters.");
        }

        if (!allowEmpty && string.IsNullOrWhiteSpace(clean))
        {
            throw new AgentNoteValidationException($"The {parameterName} must not be empty.");
        }

        return clean;
    }

    private static bool HasNoPlaceInOneLine(char c) => char.IsControl(c) || c is (char)0x2028 or (char)0x2029; // line and paragraph separators
}
