using System.Net;
using System.Net.Http.Json;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;
using JNotes.Core.Agents;
using JNotes.Web.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace JNotes.ApiTests;

/// <summary>The same host with <c>MCP_ENABLED</c> unset: agent access must not exist at all.</summary>
[Collection(ApiMcpOffCollection.Name)]
public class McpDisabledApiTests(ApiAppFixtureMcpOff app)
{
    [Fact]
    public async Task The_options_are_off_and_the_bearer_scheme_is_not_registered()
    {
        Assert.False(app.Services.GetRequiredService<IOptions<McpOptions>>().Value.Enabled);

        var schemes = app.Services.GetRequiredService<IAuthenticationSchemeProvider>();
        Assert.Null(await schemes.GetSchemeAsync(BearerTokenHandler.SchemeName));
    }

    [Fact]
    public void None_of_the_mcp_services_including_the_write_tools_and_their_budget_are_registered()
    {
        Assert.Null(app.Services.GetService<JNotes.Web.Mcp.McpRateLimiter>());
        Assert.Null(app.Services.GetService<JNotes.Web.Mcp.McpWriteRateLimiter>());
        Assert.Null(app.Services.GetService<JNotes.Web.Mcp.NoteWriteTools>());
        Assert.Null(app.Services.GetService<JNotes.Web.Mcp.NoteTools>());

        // The Core service the tools would call is plain Core wiring, but nothing exposes it without the endpoint.
        Assert.True(app.Services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(JNotes.Core.Notes.IAgentNoteService)));
    }

    [Fact]
    public async Task The_session_reports_McpEnabled_false()
    {
        using var anonymous = app.CreateClient();
        Assert.False((await ApiTestClient.ReadAsync<SessionInfo>(await anonymous.GetAsync("/api/session"))).McpEnabled);

        var client = await ApiTestClient.SignInAsync(app, app.Alice);
        Assert.False((await ApiTestClient.ReadAsync<SessionInfo>(await client.GetAsync("/api/session"))).McpEnabled);
    }

    [Fact]
    public async Task The_token_routes_are_not_mapped_even_for_a_signed_in_user()
    {
        var client = await ApiTestClient.SignInAsync(app, app.Alice);

        // Unmapped: nothing answers (a path that matches only a GET-only page route reads as 405 rather than 404).
        HttpStatusCode[] unmapped = [HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed];
        Assert.Contains((await client.GetAsync("/api/account/tokens")).StatusCode, unmapped);
        var create = await client.SendJsonAsync(HttpMethod.Post, "/api/account/tokens", new CreateApiTokenRequest("x", ApiTokenScope.Read, 90, app.Alice.Password));
        Assert.Contains(create.StatusCode, unmapped);
        Assert.Contains((await client.SendAsync(HttpMethod.Delete, $"/api/account/tokens/{Guid.NewGuid()}")).StatusCode, unmapped);

        await using var scope = app.Services.CreateAsyncScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<IApiTokenRepository>().ListForUserAsync(app.Alice.Id));
    }

    [Fact]
    public async Task A_bearer_header_authenticates_nothing()
    {
        using var http = app.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/account");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + ApiTokenSecret.Generate());

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task The_mcp_route_is_not_mapped()
    {
        var user = await app.CreateThrowawayUserAsync();
        var web = await ApiTestClient.SignInAsync(app, user);
        using var http = app.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + ApiTokenSecret.Generate());

        var post = await http.SendAsync(request);
        var anonymousGet = await http.GetAsync("/mcp");
        var signedInGet = await web.GetAsync("/mcp");

        // Unmapped: nothing answers, and in particular nothing asks for a bearer token. A POST to an unknown path meets the page
        // endpoints' antiforgery check (400), or reads as 405/404, exactly as it would for any other unknown address.
        HttpStatusCode[] unmapped = [HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed, HttpStatusCode.BadRequest];
        Assert.Contains(post.StatusCode, unmapped);
        Assert.Equal(HttpStatusCode.NotFound, anonymousGet.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, signedInGet.StatusCode);
        Assert.Empty(post.Headers.WwwAuthenticate);
    }
}
