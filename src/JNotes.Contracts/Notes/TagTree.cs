namespace JNotes.Contracts.Notes;

/// <summary>One folder of the tag tree: a tag segment, its sub-folders and the notes tagged with exactly this path.</summary>
/// <param name="Key">Identifies the folder whatever spelling its <paramref name="Label"/> currently has: the path, upper-cased.</param>
/// <param name="Label">The spelling of this segment used by the most notes.</param>
/// <param name="Path">The canonical <c>seg1/seg2</c> built from the labels.</param>
/// <param name="Count">Distinct notes in this folder and below it.</param>
public sealed record TagTreeNode(
    string Key,
    string Label,
    string Path,
    IReadOnlyList<TagTreeNode> Children,
    IReadOnlyList<NoteSummary> Notes,
    int Count);

/// <summary>The sidebar's tag tree: the top-level folders, the notes without a tag, and the two totals.</summary>
public sealed record TagTreeResult(
    IReadOnlyList<TagTreeNode> Roots,
    IReadOnlyList<NoteSummary> Untagged,
    int AllCount,
    int SharedCount);

/// <summary>
/// Turns a note list into folders by tag, where <c>a/b</c> nests. Pure (no clock or I/O), like <see cref="NoteGrouping"/>.
/// Segments group case-insensitively, although tags are case-sensitive in storage.
/// </summary>
public static class TagTree
{
    private const char Separator = '/';

    /// <summary>The trimmed, non-empty <c>/</c>-separated segments of a tag; empty when the tag has none.</summary>
    public static IReadOnlyList<string> PathSegments(string tag) =>
        tag.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The tag's segments joined with <c>/</c> (trimmed, empty ones dropped); empty when the tag has no segments.</summary>
    public static string NormalizePath(string tag) => string.Join(Separator, PathSegments(tag));

    /// <summary>
    /// True when the tag's segments start with <paramref name="pathSegments"/>, compared case-insensitively segment by
    /// segment (so <c>home/garden</c> is under <c>home</c>, <c>homework</c> is not). False for an empty path.
    /// </summary>
    public static bool IsUnder(string tag, IReadOnlyList<string> pathSegments)
    {
        if (pathSegments.Count == 0)
        {
            return false;
        }

        var segments = PathSegments(tag);
        if (segments.Count < pathSegments.Count)
        {
            return false;
        }

        for (var i = 0; i < pathSegments.Count; i++)
        {
            if (!string.Equals(segments[i], pathSegments[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The notes filed under <paramref name="path"/>: the folder and everything below it, which is what
    /// <see cref="TagTreeNode.Count"/> counts. Input order is kept and each note appears once; empty for a path with no segments.
    /// </summary>
    public static IReadOnlyList<NoteSummary> NotesUnder(IReadOnlyList<NoteSummary> notes, string path)
    {
        var segments = PathSegments(path);
        if (segments.Count == 0)
        {
            return [];
        }

        return notes.Where(note => note.Tags.Any(tag => IsUnder(tag, segments))).ToList();
    }

    /// <summary>The notes without a usable tag (the tree's "Untagged"), in input order.</summary>
    public static IReadOnlyList<NoteSummary> UntaggedNotes(IReadOnlyList<NoteSummary> notes) =>
        notes.Where(note => !HasUsableTag(note)).ToList();

    /// <summary>The folder at <paramref name="path"/> (case-insensitive, extra slashes ignored), or null when there is none.</summary>
    public static TagTreeNode? Find(TagTreeResult tree, string path)
    {
        var segments = PathSegments(path);
        if (segments.Count == 0)
        {
            return null;
        }

        TagTreeNode? node = null;
        var level = tree.Roots;
        foreach (var segment in segments)
        {
            node = level.FirstOrDefault(n => string.Equals(n.Label, segment, StringComparison.OrdinalIgnoreCase));
            if (node is null)
            {
                return null;
            }

            level = node.Children;
        }

        return node;
    }

    private static bool HasUsableTag(NoteSummary note) => note.Tags.Any(tag => PathSegments(tag).Count > 0);

    public static TagTreeResult Build(IReadOnlyList<NoteSummary> notes)
    {
        var root = new Folder();
        var untagged = new List<NoteSummary>();

        foreach (var note in notes)
        {
            foreach (var tag in note.Tags)
            {
                var segments = PathSegments(tag);
                if (segments.Count == 0)
                {
                    continue;
                }

                var folder = root;
                foreach (var segment in segments)
                {
                    folder = folder.Child(segment);
                    folder.Use(segment, note.Id);
                }

                folder.Notes.TryAdd(note.Id, note);
            }

            if (!HasUsableTag(note))
            {
                untagged.Add(note);
            }
        }

        return new TagTreeResult(
            BuildChildren(root, parentPath: null),
            SortNotes(untagged),
            notes.Count,
            notes.Count(n => n.SharedWithMe is not null));
    }

    private static List<TagTreeNode> BuildChildren(Folder parent, string? parentPath) =>
        parent.Children.Values
            .Select(folder => BuildNode(folder, parentPath))
            .OrderBy(node => node.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static TagTreeNode BuildNode(Folder folder, string? parentPath)
    {
        var label = folder.Spellings
            .OrderByDescending(s => s.Value.Count)
            .ThenBy(s => s.Key, StringComparer.Ordinal)
            .First().Key;
        var path = parentPath is null ? label : parentPath + Separator + label;

        return new TagTreeNode(
            path.ToUpperInvariant(),
            label,
            path,
            BuildChildren(folder, path),
            SortNotes(folder.Notes.Values),
            folder.SubtreeNotes.Count);
    }

    // By title; notes without one (shown as "Untitled") come last.
    private static List<NoteSummary> SortNotes(IEnumerable<NoteSummary> notes) =>
        notes
            .OrderBy(n => string.IsNullOrWhiteSpace(n.Title))
            .ThenBy(n => n.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private sealed class Folder
    {
        public Dictionary<string, Folder> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Spelling of this segment -> the notes that spell it that way.</summary>
        public Dictionary<string, HashSet<Guid>> Spellings { get; } = new(StringComparer.Ordinal);

        /// <summary>Notes tagged with exactly this path.</summary>
        public Dictionary<Guid, NoteSummary> Notes { get; } = [];

        public HashSet<Guid> SubtreeNotes { get; } = [];

        public Folder Child(string segment)
        {
            if (!Children.TryGetValue(segment, out var child))
            {
                Children[segment] = child = new Folder();
            }

            return child;
        }

        public void Use(string spelling, Guid noteId)
        {
            if (!Spellings.TryGetValue(spelling, out var users))
            {
                Spellings[spelling] = users = [];
            }

            users.Add(noteId);
            SubtreeNotes.Add(noteId);
        }
    }
}
