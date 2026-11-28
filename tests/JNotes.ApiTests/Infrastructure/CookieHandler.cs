using System.Net;

namespace JNotes.ApiTests.Infrastructure;

/// <summary>
/// A minimal cookie jar for the in-process TestServer client (<c>WebApplicationFactory.CreateDefaultClient</c> has none):
/// stores every <c>Set-Cookie</c> and replays the matching cookies, so a session survives across calls like a browser's.
/// </summary>
internal sealed class CookieHandler : DelegatingHandler
{
    private readonly CookieContainer _cookies = new();

    public void Add(Uri uri, Cookie cookie) => _cookies.Add(uri, cookie);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        var cookieHeader = _cookies.GetCookieHeader(uri);
        if (cookieHeader.Length > 0)
        {
            request.Headers.Remove("Cookie");
            request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
        }

        var response = await base.SendAsync(request, cancellationToken);

        if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            foreach (var setCookie in setCookies)
            {
                _cookies.SetCookies(uri, setCookie);
            }
        }

        return response;
    }
}
