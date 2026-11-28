using System.Net.Http.Json;

namespace JNotes.Client.Auth;

/// <summary>
/// What <c>GET /api/session</c> told the browser: identity, the antiforgery token, the time zone and the PDF flag.
/// Loaded once before the app starts; <see cref="RefreshAsync"/> re-reads it when the antiforgery token went stale.
/// Uses the bare <see cref="HttpClient"/> (not <see cref="Api.JNotesApiClient"/>, which depends on this).
/// </summary>
public sealed class ClientSession(HttpClient http)
{
    private static readonly SessionInfo Anonymous = new(false, null, null, null, null, "UTC", false);

    public SessionInfo Current { get; private set; } = Anonymous;

    public async Task LoadAsync(CancellationToken cancellationToken = default) =>
        Current = await http.GetFromJsonAsync(ApiRoutes.Session, JNotesJsonContext.Default.SessionInfo, cancellationToken) ?? Anonymous;

    public Task RefreshAsync(CancellationToken cancellationToken = default) => LoadAsync(cancellationToken);
}
