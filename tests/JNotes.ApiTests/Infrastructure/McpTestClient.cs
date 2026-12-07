using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using JNotes.Contracts.Api;

namespace JNotes.ApiTests.Infrastructure;

/// <summary>What a <c>tools/call</c> answered: the deliberate error flag and the text content (JSON for a success).</summary>
public sealed record McpToolResult(bool IsError, string Text, JsonElement? Structured)
{
    /// <summary>The text parsed as JSON; only a success carries any.</summary>
    public JsonElement Json => JsonDocument.Parse(Text).RootElement.Clone();
}

/// <summary>
/// A hand-rolled streamable-HTTP MCP client over the in-process server: one JSON-RPC message per POST with the
/// <c>Accept</c> header the SDK insists on, the SSE-framed answer parsed back (the SDK may also answer plain JSON).
/// Stateless server, so there is no session id to carry.
/// </summary>
public sealed class McpTestClient(HttpClient http, string? bearer)
{
    private int _nextId;

    public HttpClient Http { get; } = http;

    /// <summary>Posts a raw body with the headers MCP requires; <paramref name="bearerOverride"/> replaces the client's token (null header = none).</summary>
    public Task<HttpResponseMessage> PostRawAsync(string json, bool includeAccept = true, string? bearerOverride = null, bool useBearerOverride = false)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (includeAccept)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        }

        var token = useBearerOverride ? bearerOverride : bearer;
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        }

        return Http.SendAsync(request);
    }

    public Task<HttpResponseMessage> PostRequestAsync(string method, object? @params = null, string? bearerOverride = null, bool useBearerOverride = false) =>
        PostRawAsync(Envelope(method, @params, Interlocked.Increment(ref _nextId)), true, bearerOverride, useBearerOverride);

    /// <summary>Sends a JSON-RPC request and returns the parsed response message (<c>result</c> or <c>error</c>).</summary>
    public async Task<JsonElement> RequestAsync(string method, object? @params = null)
    {
        var response = await PostRequestAsync(method, @params);
        Assert.True(response.IsSuccessStatusCode, $"{method} answered HTTP {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await ReadMessageAsync(response);
    }

    public async Task<McpToolResult> CallToolAsync(string name, object? arguments = null)
    {
        var message = await RequestAsync("tools/call", new { name, arguments = arguments ?? new { } });
        Assert.True(message.TryGetProperty("result", out var result), $"tools/call {name} returned a protocol error: {message}");
        var text = string.Concat(result.GetProperty("content").EnumerateArray()
            .Where(c => c.GetProperty("type").GetString() == "text")
            .Select(c => c.GetProperty("text").GetString()));
        var isError = result.TryGetProperty("isError", out var flag) && flag.GetBoolean();
        JsonElement? structured = result.TryGetProperty("structuredContent", out var sc) ? sc.Clone() : null;
        return new McpToolResult(isError, text, structured);
    }

    public async Task<JsonElement> InitializeAsync() =>
        await RequestAsync("initialize", new
        {
            protocolVersion = "2025-06-18",
            capabilities = new { },
            clientInfo = new { name = "jnotes-tests", version = "1.0" },
        });

    public static string Envelope(string method, object? @params, int id) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params });

    /// <summary>The JSON-RPC message of a response: the first SSE <c>data:</c> line, or the whole body when it is plain JSON.</summary>
    public static async Task<JsonElement> ReadMessageAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        var json = response.Content.Headers.ContentType?.MediaType == "text/event-stream"
            ? string.Join("", body.Split('\n').Where(l => l.StartsWith("data:", StringComparison.Ordinal)).Select(l => l["data:".Length..].TrimStart()).Take(1))
            : body;
        Assert.False(string.IsNullOrWhiteSpace(json), $"No JSON-RPC message in the response: {body}");
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    /// <summary>A personal access token for <paramref name="user"/>, created through the real endpoint.</summary>
    public static async Task<CreatedApiToken> CreateTokenAsync(ApiAppFixture app, ApiUser user, ApiTokenScope scope = ApiTokenScope.Read, int? days = 90)
    {
        var client = await ApiTestClient.SignInAsync(app, user);
        var response = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", new CreateApiTokenRequest("test agent", scope, days, user.Password));
        return await ApiTestClient.ReadAsync<CreatedApiToken>(response);
    }
}
