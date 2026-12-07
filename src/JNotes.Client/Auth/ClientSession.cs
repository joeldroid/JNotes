using System.Net.Http.Json;

namespace JNotes.Client.Auth;

/// <summary>
/// What <c>GET /api/session</c> told the browser: identity, the antiforgery token, the time zone and the PDF and MCP flags.
/// Loaded once before the app starts; <see cref="RefreshIfSameUserAsync"/> re-reads it when the antiforgery token went
/// stale, but adopts the result only if it is still the same signed-in user (a write must never be resent as someone else).
/// Uses the bare <see cref="HttpClient"/> (not <see cref="Api.JNotesApiClient"/>, which depends on this).
/// </summary>
public sealed class ClientSession(HttpClient http)
{
    private static readonly SessionInfo Anonymous = new(false, null, null, null, null, "UTC", false, false);

    public SessionInfo Current { get; private set; } = Anonymous;

    public async Task LoadAsync(CancellationToken cancellationToken = default) =>
        Current = await http.GetFromJsonAsync(ApiRoutes.Session, JNotesJsonContext.Default.SessionInfo, cancellationToken) ?? Anonymous;

    /// <summary>
    /// Re-reads <c>/api/session</c>. Adopts it and returns <c>true</c> only if it is authenticated as the same user as
    /// <see cref="Current"/>; otherwise (signed out, or another user signed in from another tab) leaves <see cref="Current"/>
    /// unchanged and returns <c>false</c>, so a cancelled redirect can't make later writes succeed as the new user.
    /// </summary>
    public async Task<bool> RefreshIfSameUserAsync(CancellationToken cancellationToken = default)
    {
        var fresh = await http.GetFromJsonAsync(ApiRoutes.Session, JNotesJsonContext.Default.SessionInfo, cancellationToken) ?? Anonymous;
        if (fresh.IsAuthenticated && fresh.UserId is { } id && id == Current.UserId)
        {
            Current = fresh;
            return true;
        }

        return false;
    }
}
