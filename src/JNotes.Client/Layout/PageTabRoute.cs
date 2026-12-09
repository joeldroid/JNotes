using JNotes.Client.Components;

namespace JNotes.Client.Layout;

/// <summary>
/// What the page tab (the one tab every page that isn't a note shares) shows for a URL, and what of that URL may be
/// remembered. A page URL here is base-relative with a leading slash and no fragment (<see cref="Normalize"/>). No Blazor,
/// so the rules can be unit-tested.
/// </summary>
public static class PageTabRoute
{
    private const int MaxStoredPathLength = 64;

    // The only paths written to the browser's storage, in their canonical spelling: no query, because search text and tag
    // names are the user's content.
    private static readonly string[] StorablePaths =
        ["/", "/shared", "/trash", "/tags", "/account", "/account/change-password", "/account/agents", "/settings"];

    /// <summary>A base-relative URI (<c>NavigationManager.ToBaseRelativePath</c>) as a page URL: <c>""</c> is <c>/</c>.</summary>
    public static string Normalize(string baseRelativeUri)
    {
        var fragment = baseRelativeUri.IndexOf('#');
        return "/" + (fragment < 0 ? baseRelativeUri : baseRelativeUri[..fragment]);
    }

    /// <summary>The page's heading, told from its URL alone. A tag page's segments are spelled as in the URL.</summary>
    public static string Title(string pageUrl) => Path(pageUrl) switch
    {
        "/" => IsSearch(pageUrl) ? "Search" : "All notes",
        "/shared" => "Shared with me",
        "/trash" => "Trash",
        "/tags" => TagsTitle(pageUrl),
        "/account" => "My account",
        "/account/change-password" => "Change password",
        "/account/agents" => "Connected agents",
        "/settings" => "Administration",
        "/access-denied" => "Access denied",
        _ => "Not found",
    };

    public static IconName Icon(string pageUrl) => Path(pageUrl) switch
    {
        "/" => IsSearch(pageUrl) ? IconName.Search : IconName.Files,
        "/shared" => IconName.Users,
        "/trash" => IconName.Trash,
        "/tags" => IconName.Tags,
        "/account" or "/account/change-password" or "/account/agents" => IconName.User,
        "/settings" => IconName.Settings,
        _ => IconName.FileText,
    };

    /// <summary>The path to store for a page: one of the allowlisted paths, <c>/</c> for any other page.</summary>
    public static string StorablePath(string pageUrl) => Allowlisted(Path(pageUrl)) ?? "/";

    /// <summary>A stored path, which is not trusted: an allowlisted path and nothing more, else null.</summary>
    public static string? CanonicalStoredPath(string? stored) =>
        stored is { Length: <= MaxStoredPathLength } ? Allowlisted(stored) : null;

    /// <summary>Administration, the one page that isn't in the WebAssembly render mode.</summary>
    public static bool IsServerPage(string pageUrl) => Path(pageUrl) == "/settings";

    private static string? Allowlisted(string path) =>
        Array.Find(StorablePaths, known => string.Equals(known, path, StringComparison.OrdinalIgnoreCase));

    // Without query and trailing slash; a page this class knows comes out in its canonical spelling.
    private static string Path(string url)
    {
        var query = url.IndexOf('?');
        var path = (query < 0 ? url : url[..query]).TrimEnd('/');
        if (path.Length == 0)
        {
            return "/";
        }

        if (string.Equals(path, "/access-denied", StringComparison.OrdinalIgnoreCase))
        {
            return "/access-denied";
        }

        return Allowlisted(path) ?? path;
    }

    // The first value of that name, decoded as the pages' [SupplyParameterFromQuery] does: a broken escape stays as it is.
    private static string? Query(string url, string name)
    {
        var start = url.IndexOf('?');
        if (start < 0)
        {
            return null;
        }

        foreach (var pair in url[(start + 1)..].Split('&'))
        {
            var equals = pair.IndexOf('=');
            if (equals >= 0 && string.Equals(pair[..equals], name, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(pair[(equals + 1)..].Replace('+', ' '));
            }
        }

        return null;
    }

    private static bool IsSearch(string url) => !string.IsNullOrWhiteSpace(Query(url, "q"));

    // The tag page's own three headings (TagNotes.razor).
    private static string TagsTitle(string url)
    {
        if (string.Equals(Query(url, "untagged"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return "Notes without a tag";
        }

        var segments = TagTree.PathSegments(Query(url, "path") ?? "");
        return segments.Count > 0 ? string.Join(" / ", segments) : "Tags";
    }
}
