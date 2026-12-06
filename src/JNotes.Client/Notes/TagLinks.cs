using JNotes.Contracts.Notes;

namespace JNotes.Client.Notes;

/// <summary>One link of a tag breadcrumb: a folder's label as spelled, and the tag page that lists it.</summary>
public sealed record TagCrumb(string Label, string Href);

/// <summary>
/// The URLs of the tag page (<c>/tags</c>). The path travels as one escaped query value, so a tag may hold any
/// character (<c>?</c>, <c>#</c>, <c>%</c>, <c>&amp;</c>, <c>+</c>) and a segment of <c>.</c> or <c>..</c> is never
/// normalised away by the browser. Pure, like <see cref="TagTree"/>.
/// </summary>
public static class TagLinks
{
    public const string IndexHref = "/tags";

    public const string UntaggedHref = "/tags?untagged=true";

    /// <summary>The tag page for a tag or folder path; the index when the tag has no usable segment.</summary>
    public static string For(string tag)
    {
        var normalized = TagTree.NormalizePath(tag);
        return normalized.Length == 0 ? IndexHref : "/tags?path=" + Uri.EscapeDataString(normalized);
    }

    /// <summary>One link per folder of the tag, each labelled as spelled and pointing at that prefix's page.</summary>
    public static IReadOnlyList<TagCrumb> Crumbs(string tag)
    {
        var segments = TagTree.PathSegments(tag);
        var crumbs = new List<TagCrumb>(segments.Count);
        for (var i = 0; i < segments.Count; i++)
        {
            crumbs.Add(new TagCrumb(segments[i], For(string.Join('/', segments.Take(i + 1)))));
        }

        return crumbs;
    }
}
