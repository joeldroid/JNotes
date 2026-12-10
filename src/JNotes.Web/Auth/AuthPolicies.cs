namespace JNotes.Web.Auth;

/// <summary>The authorization policy names registered in <c>Program.cs</c>.</summary>
internal static class AuthPolicies
{
    /// <summary>
    /// Requires the Admin role claim. Safe only because <see cref="CookiePrincipalValidator"/> rejects, on every request, a
    /// cookie whose role differs from the live <c>Users</c> row.
    /// </summary>
    public const string AdminOnly = "AdminOnly";
}
