using System.Net;
using System.Text;
using System.Text.Json;
using JNotes.Client.Api;
using JNotes.Client.Auth;
using JNotes.Contracts.Api;

namespace JNotes.ApiTests;

/// <summary>
/// The antiforgery retry in <see cref="JNotesApiClient"/> against a canned server (no fixture): when the refreshed session is
/// no longer the same signed-in user, the write must go to the unauthorized handler instead of being resent.
/// </summary>
public class ApiClientSessionChangeTests
{
    private sealed class CountingUnauthorizedHandler : IUnauthorizedHandler
    {
        public int Calls { get; private set; }

        public void OnUnauthorized() => Calls++;
    }

    /// <summary><c>GET /api/session</c> answers each queued session in turn; <c>POST /api/notes</c> always fails antiforgery.</summary>
    private sealed class CannedHandler(params SessionInfo[] sessions) : HttpMessageHandler
    {
        private int _sessionCalls;

        public int PostCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/api/session")
            {
                var session = sessions[Math.Min(_sessionCalls++, sessions.Length - 1)];
                return Task.FromResult(Json(HttpStatusCode.OK, JsonSerializer.Serialize(session, JNotesJsonContext.Default.SessionInfo)));
            }

            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/api/notes")
            {
                PostCount++;
                return Task.FromResult(Json(HttpStatusCode.BadRequest, """{"status":400,"code":"antiforgery"}"""));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private static SessionInfo Authenticated(Guid id) => new(true, id, "alice", "Member", "token", "UTC", false, false);

    private static readonly SessionInfo Anonymous = new(false, null, null, null, null, "UTC", false, false);

    [Fact]
    public async Task An_antiforgery_failure_whose_refreshed_session_is_anonymous_goes_to_login_without_a_retry()
    {
        var alice = Guid.NewGuid();
        var handler = new CannedHandler(Authenticated(alice), Anonymous);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") };
        var session = new ClientSession(http);
        await session.LoadAsync();
        var unauthorized = new CountingUnauthorizedHandler();
        var notes = new HttpNoteService(new JNotesApiClient(http, session, unauthorized));

        var ex = await Assert.ThrowsAsync<ApiException>(() => notes.CreateAsync("t", [], "b"));

        Assert.True(ex.IsUnauthorized);
        Assert.Equal(1, handler.PostCount);
        Assert.Equal(1, unauthorized.Calls);
        Assert.Equal(alice, session.Current.UserId);
    }
}
