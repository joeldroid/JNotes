namespace JNotes.Web.Auth;

/// <summary>
/// Guards post-sign-in redirects. A <c>returnUrl</c> arrives from a query string anyone can craft, so only a path on
/// this site may be followed; everything else falls back to the home page.
/// </summary>
internal static class LocalUrl
{
    /// <summary>
    /// <paramref name="url"/> if it is a path on this site (<c>/</c>, <c>/notes/x?q=1</c>), otherwise <c>/</c>.
    /// Rejects absolute URLs, protocol-relative <c>//host</c>, <c>/\host</c> (browsers treat <c>\</c> as <c>/</c>),
    /// paths that do not start with <c>/</c>, and any control character (header/line-break tricks).
    /// </summary>
    public static string OrHome(string? url) => IsLocal(url) ? url! : "/";

    public static bool IsLocal(string? url)
    {
        if (string.IsNullOrEmpty(url) || url[0] != '/')
        {
            return false;
        }

        if (url.Length > 1 && url[1] is '/' or '\\')
        {
            return false;
        }

        foreach (var c in url)
        {
            if (c is '\\' || char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }
}
