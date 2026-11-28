namespace JNotes.Web.Auth;

/// <summary>
/// Cross-site request check for plain form posts that carry no antiforgery token (<c>POST /logout</c>).
/// Browsers attach <c>Sec-Fetch-Site</c> to every request and page script cannot forge or remove it, so a post
/// started by another site is identifiable. The sign-out form is rendered by interactive components with prerender
/// off, where <c>&lt;AntiforgeryToken /&gt;</c> has no token to emit, hence this instead of a token.
/// </summary>
internal static class SameOriginRequest
{
    /// <summary>
    /// False only when the browser says the request came from another site or origin. A request with no
    /// <c>Sec-Fetch-Site</c> header (a non-browser client, or a very old browser) is allowed: the auth cookie is
    /// SameSite=Lax, so a cross-site POST there does not carry the session anyway.
    /// </summary>
    public static bool IsAllowed(HttpRequest request)
    {
        var site = request.Headers["Sec-Fetch-Site"].ToString();
        return site.Length == 0
            || site.Equals("same-origin", StringComparison.OrdinalIgnoreCase)
            || site.Equals("none", StringComparison.OrdinalIgnoreCase);
    }
}
