using System.Net;
using System.Text.Json;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;

namespace JNotes.ApiTests;

/// <summary>
/// The tighter per-token budget for write tool calls, on a host whose write budget is 2 calls with no refill during the test run (see
/// <see cref="ApiAppFixtureTinyMcpWriteRateLimit"/>) and whose read budget is the default. The write tools take the budget themselves, so
/// a refusal is an ordinary <c>isError</c> tool result with the delay, whatever shape the request has.
/// </summary>
[Collection(ApiMcpWriteRateLimitCollection.Name)]
public class McpWriteRateLimitTests(ApiAppFixtureTinyMcpWriteRateLimit app)
{
    private async Task<(ApiUser User, ApiTestClient Web, McpTestClient Mcp)> NewAgentAsync(ApiTokenScope scope = ApiTokenScope.ReadWrite)
    {
        var user = await app.CreateThrowawayUserAsync();
        var web = await ApiTestClient.SignInAsync(app, user);
        var token = await McpTestClient.CreateTokenAsync(app, user, scope);
        return (user, web, new McpTestClient(app.CreateClient(), token.Secret));
    }

    private static int NoteCount(McpToolResult search) => search.Json.GetProperty("notes").GetArrayLength();

    [Fact]
    public async Task Write_calls_past_the_write_budget_are_refused_with_the_delay_and_write_nothing_while_reads_are_unaffected()
    {
        var (_, _, mcp) = await NewAgentAsync();

        for (var i = 0; i < ApiAppFixtureTinyMcpWriteRateLimit.WriteBurst; i++)
        {
            Assert.False((await mcp.CallToolAsync("create_note", new { title = $"within budget {i}" })).IsError);
        }

        var refused = await mcp.CallToolAsync("create_note", new { title = "over budget" });
        var refusedAgain = await mcp.CallToolAsync("append_to_note", new { id = Guid.NewGuid(), text = "x" });

        Assert.True(refused.IsError);
        Assert.Contains("retry after", refused.Text);
        Assert.Matches(@"retry after \d+ seconds", refused.Text);
        Assert.True(refusedAgain.IsError);
        Assert.Contains("retry after", refusedAgain.Text);
        // Reads keep working (they spend only the read budget), and the refused create never happened.
        var all = await mcp.CallToolAsync("search_notes", new { limit = 50 });
        Assert.False(all.IsError);
        Assert.Equal(ApiAppFixtureTinyMcpWriteRateLimit.WriteBurst, NoteCount(all));
        Assert.DoesNotContain("over budget", all.Text);
    }

    [Fact]
    public async Task Each_token_has_its_own_write_bucket()
    {
        var (_, _, first) = await NewAgentAsync();
        var (_, _, second) = await NewAgentAsync();
        for (var i = 0; i < ApiAppFixtureTinyMcpWriteRateLimit.WriteBurst; i++)
        {
            await first.CallToolAsync("create_note", new { title = $"first {i}" });
        }

        Assert.Contains("retry after", (await first.CallToolAsync("create_note", new { title = "over" })).Text);
        Assert.False((await second.CallToolAsync("create_note", new { title = "unaffected" })).IsError);
    }

    [Fact]
    public async Task A_refused_scope_or_a_read_does_not_spend_the_write_budget()
    {
        var (_, _, readOnly) = await NewAgentAsync(ApiTokenScope.Read);
        var (_, _, readWrite) = await NewAgentAsync();

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(McpErrorsText.ReadOnly, (await readOnly.CallToolAsync("create_note", new { title = "x" })).Text);
            await readWrite.CallToolAsync("search_notes");
        }

        // Nothing above touched the read/write token's write bucket.
        for (var i = 0; i < ApiAppFixtureTinyMcpWriteRateLimit.WriteBurst; i++)
        {
            Assert.False((await readWrite.CallToolAsync("create_note", new { title = $"still allowed {i}" })).IsError);
        }
    }

    [Fact]
    public async Task A_batched_request_cannot_slip_extra_writes_past_the_budget()
    {
        var (_, _, mcp) = await NewAgentAsync();
        var calls = Enumerable.Range(0, 5).Select(i => new
        {
            jsonrpc = "2.0",
            id = i + 1,
            method = "tools/call",
            @params = new { name = "create_note", arguments = new { title = $"batched {i}" } },
        });

        // Whether the transport rejects a JSON-RPC batch or runs it, at most the budget's worth of notes may be created.
        var response = await mcp.PostRawAsync(JsonSerializer.Serialize(calls));
        _ = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest or HttpStatusCode.Accepted, response.StatusCode.ToString());
        Assert.InRange(NoteCount(await mcp.CallToolAsync("search_notes", new { limit = 50 })), 0, ApiAppFixtureTinyMcpWriteRateLimit.WriteBurst);
    }

    [Fact]
    public async Task Concurrent_write_calls_are_still_bounded_by_the_budget()
    {
        var (_, _, mcp) = await NewAgentAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() => mcp.CallToolAsync("create_note", new { title = $"parallel {i}" }))));

        Assert.Equal(ApiAppFixtureTinyMcpWriteRateLimit.WriteBurst, results.Count(r => !r.IsError));
        Assert.Equal(ApiAppFixtureTinyMcpWriteRateLimit.WriteBurst, NoteCount(await mcp.CallToolAsync("search_notes", new { limit = 50 })));
    }

    private static class McpErrorsText
    {
        public const string ReadOnly = "This token is read-only. Create a read/write token under My account → Connected agents.";
    }
}
