namespace JNotes.Client.Layout;

/// <summary>A note page's URL: which note (<c>null</c> for the unsaved draft) and whether it is shown in Source.</summary>
public sealed record NoteRoute(Guid? NoteId, bool Edit)
{
    /// <summary>Null for every URL that isn't a note page.</summary>
    public static NoteRoute? Parse(string baseRelativePath)
    {
        var end = baseRelativePath.IndexOfAny(['?', '#']);
        var segments = (end < 0 ? baseRelativePath : baseRelativePath[..end]).TrimEnd('/').Split('/');
        if (segments.Length is < 2 or > 3 || !Is(segments[0], "notes"))
        {
            return null;
        }

        if (segments.Length == 2 && Is(segments[1], "new"))
        {
            return new NoteRoute(null, Edit: true);
        }

        if (!Guid.TryParse(segments[1], out var id) || id == Guid.Empty)
        {
            return null;
        }

        if (segments.Length == 2)
        {
            return new NoteRoute(id, Edit: false);
        }

        return Is(segments[2], "edit") ? new NoteRoute(id, Edit: true) : null;
    }

    private static bool Is(string segment, string expected) => string.Equals(segment, expected, StringComparison.OrdinalIgnoreCase);
}
