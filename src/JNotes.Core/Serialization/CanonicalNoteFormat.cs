namespace JNotes.Core.Serialization;

/// <summary>
/// Whether a note file is exactly what JNotes itself would have written for the note it holds
/// (<c>Serialize(Deserialize(raw)) == raw</c>). Pure, no I/O.
/// </summary>
/// <remarks>
/// A background writer (an agent) that rewrites a file through the serializer silently drops anything the serializer
/// doesn't model: extra front matter keys, CRLF line endings, blank lines before the body. Such a writer only touches a
/// canonical file, so the only thing a write can change is the part it means to. (A user's own editor save still
/// normalises, as it always did.)
/// </remarks>
public static class CanonicalNoteFormat
{
    private static readonly NoteMarkdownSerializer DefaultSerializer = new();

    /// <summary>True when <paramref name="raw"/> parses and writes back byte for byte; false when it doesn't parse.</summary>
    public static bool IsCanonical(string raw) => TryRead(raw, DefaultSerializer, out _);

    /// <inheritdoc cref="IsCanonical(string)"/>
    public static bool IsCanonical(string raw, INoteMarkdownSerializer serializer) => TryRead(raw, serializer, out _);

    /// <summary>Parses <paramref name="raw"/>; <paramref name="note"/> is set only when the file is canonical.</summary>
    public static bool TryRead(string raw, INoteMarkdownSerializer serializer, out Note note)
    {
        note = null!;
        Note parsed;
        try
        {
            parsed = serializer.Deserialize(raw);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Not only NoteParseException: a malformed value (a bad date) may surface as another exception type.
            return false;
        }

        if (!string.Equals(serializer.Serialize(parsed), raw, StringComparison.Ordinal))
        {
            return false;
        }

        note = parsed;
        return true;
    }
}
