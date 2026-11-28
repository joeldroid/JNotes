namespace JNotes.Client.Auth;

/// <summary>Builds the <c>/login</c> URL a signed-out browser is sent to.</summary>
public static class LoginUrl
{
    /// <summary>
    /// <c>/login?returnUrl=/…</c> for a base-relative path (<c>NavigationManager.ToBaseRelativePath</c>, given a leading
    /// slash because the login page only follows a local absolute path), or plain
    /// <c>/login</c> when the path is the app root (empty, or only a query string or fragment such as <c>?q=zz</c>),
    /// where a <c>returnUrl</c> would only be noise.
    /// </summary>
    public static string For(string baseRelativePath) =>
        string.IsNullOrEmpty(baseRelativePath) || baseRelativePath[0] is '?' or '#'
            ? "/login"
            : $"/login?returnUrl={Uri.EscapeDataString("/" + baseRelativePath)}";
}
