using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using JNotes.Contracts.Api;

namespace JNotes.ApiTests.Infrastructure;

/// <summary>
/// A signed-in in-process client. Sign-in goes through the real static-SSR <c>/login</c> form (GET it, post back every
/// hidden input plus the username/password fields, whose <c>name</c> is read from the HTML rather than hard-coded), then
/// <c>GET /api/session</c> supplies the antiforgery token that every non-GET call must send.
/// </summary>
public sealed partial class ApiTestClient
{
    private static readonly JsonSerializerOptions Json = JNotesJsonContext.Default.Options;

    private ApiTestClient(HttpClient http, ApiUser user)
    {
        Http = http;
        User = user;
    }

    public HttpClient Http { get; }

    public ApiUser User { get; }

    /// <summary>The antiforgery token from the last <c>GET /api/session</c>.</summary>
    public string? CsrfToken { get; set; }

    public static async Task<ApiTestClient> SignInAsync(ApiAppFixture fixture, ApiUser user, params DelegatingHandler[] handlers)
    {
        var http = fixture.CreateClient(handlers);
        await LoginAsync(http, user.Username, user.Password);

        var client = new ApiTestClient(http, user);
        await client.RefreshSessionAsync();
        return client;
    }

    /// <summary>A client carrying a minted auth cookie (see <c>TestAuthCookie</c>) instead of a form sign-in.</summary>
    public static async Task<ApiTestClient> FromCookieAsync(ApiAppFixture fixture, ApiUser user, string name, string value)
    {
        var client = new ApiTestClient(fixture.CreateClientWithCookie(name, value), user);
        await client.RefreshSessionAsync();
        return client;
    }

    /// <summary>Posts the real <c>/login</c> form and throws unless the response is a redirect away from it.</summary>
    public static async Task<string> LoginAsync(HttpClient http, string username, string password, string? returnUrl = null)
    {
        var response = await PostLoginFormAsync(http, username, password, returnUrl);
        var location = response.Headers.Location?.ToString() ?? "";
        if (response.StatusCode != HttpStatusCode.Redirect && response.StatusCode != HttpStatusCode.Found
            || location.Contains("/login", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Sign-in as '{username}' failed: HTTP {(int)response.StatusCode}, Location '{location}'.");
        }

        return location;
    }

    /// <summary>Posts the real <c>/login</c> form and returns whatever comes back.</summary>
    public static async Task<HttpResponseMessage> PostLoginFormAsync(HttpClient http, string username, string password, string? returnUrl = null)
    {
        var loginUrl = returnUrl is null ? "/login" : $"/login?returnUrl={Uri.EscapeDataString(returnUrl)}";
        var page = await http.GetAsync(loginUrl);
        page.EnsureSuccessStatusCode();
        var html = await page.Content.ReadAsStringAsync();

        var form = new List<KeyValuePair<string, string>>();
        foreach (Match input in InputTag().Matches(html))
        {
            var attributes = Attribute().Matches(input.Value)
                .ToDictionary(m => m.Groups[1].Value.ToLowerInvariant(), m => WebUtility.HtmlDecode(m.Groups[2].Value));
            attributes.TryGetValue("name", out var name);
            attributes.TryGetValue("id", out var id);
            attributes.TryGetValue("type", out var type);
            if (name is null)
            {
                continue;
            }

            if (string.Equals(type, "hidden", StringComparison.OrdinalIgnoreCase))
            {
                form.Add(new(name, attributes.GetValueOrDefault("value") ?? ""));
            }
            else if (id == "username")
            {
                form.Add(new(name, username));
            }
            else if (id == "password")
            {
                form.Add(new(name, password));
            }
        }

        return await http.PostAsync(loginUrl, new FormUrlEncodedContent(form));
    }

    public async Task RefreshSessionAsync()
    {
        var session = await ReadAsync<SessionInfo>(await Http.GetAsync("/api/session"));
        Assert.True(session.IsAuthenticated, "Signing in should authenticate the session.");
        CsrfToken = session.AntiforgeryToken;
    }

    public Task<HttpResponseMessage> GetAsync(string url) => Http.GetAsync(url);

    /// <summary>Sends a request with <paramref name="body"/> as JSON and the antiforgery header (or <paramref name="token"/> instead of it).</summary>
    public Task<HttpResponseMessage> SendJsonAsync<T>(HttpMethod method, string url, T body, bool csrf = true, string? token = null) =>
        SendAsync(method, url, JsonContent.Create(body, options: Json), csrf, token);

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, HttpContent? content = null, bool csrf = true, string? token = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (csrf && (token ?? CsrfToken) is { } value)
        {
            request.Headers.TryAddWithoutValidation(ApiHeaders.Antiforgery, value);
        }

        return Http.SendAsync(request);
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"Expected success but got HTTP {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<T>(text, Json)!;
    }

    /// <summary>The <see cref="ApiProblem.Code"/> of a failed response (null if it isn't a problem document).</summary>
    public static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        try
        {
            return JsonSerializer.Deserialize(text, JNotesJsonContext.Default.ApiProblem)?.Code;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static async Task AssertProblemAsync(HttpStatusCode status, string code, HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(status == response.StatusCode, $"Expected HTTP {(int)status} but got {(int)response.StatusCode}: {body}");
        Assert.Equal(code, JsonSerializer.Deserialize(body, JNotesJsonContext.Default.ApiProblem)?.Code);
    }

    [GeneratedRegex("<input\\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex InputTag();

    [GeneratedRegex("([a-zA-Z_:-]+)\\s*=\\s*\"([^\"]*)\"")]
    private static partial Regex Attribute();

    // ---- note helpers used by several test classes ----

    public async Task<Note> CreateNoteAsync(string title, string body = "", params string[] tags)
    {
        var response = await SendJsonAsync(HttpMethod.Post, "/api/notes", new CreateNoteRequest(title, tags, body));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<Note>(response);
    }

    public async Task<NoteWithAccess> GetNoteAsync(Guid id) => await ReadAsync<NoteWithAccess>(await GetAsync($"/api/notes/{id}"));

    public async Task ShareAsync(Guid noteId, ApiUser recipient, NoteSharePermission permission)
    {
        var response = await SendJsonAsync(HttpMethod.Put, $"/api/notes/{noteId}/shares/{recipient.Id}", new SetShareRequest(permission));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }
}
