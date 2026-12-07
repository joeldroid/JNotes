using System.Net;
using JNotes.ApiTests.Infrastructure;

namespace JNotes.ApiTests;

/// <summary>
/// The per-token request budget of <c>/mcp</c>, on a host whose budget is 3 requests with no refill during the test run (see
/// <see cref="ApiAppFixtureTinyMcpRateLimit"/>). The production numbers (a burst of 60, one back per second) are the options' defaults.
/// </summary>
[Collection(ApiMcpRateLimitCollection.Name)]
public class McpRateLimitTests(ApiAppFixtureTinyMcpRateLimit app)
{
    private async Task<McpTestClient> NewTokenClientAsync()
    {
        var user = await app.CreateThrowawayUserAsync();
        var token = await McpTestClient.CreateTokenAsync(app, user);
        return new McpTestClient(app.CreateClient(), token.Secret);
    }

    [Fact]
    public void The_defaults_are_sixty_requests_a_minute()
    {
        var options = new JNotes.Web.Mcp.McpRateLimitOptions();

        Assert.Equal(60, options.Burst);
        Assert.Equal(1, options.RefillPerPeriod);
        Assert.Equal(TimeSpan.FromSeconds(1), options.RefillPeriod);
    }

    [Fact]
    public void The_write_defaults_are_ten_calls_a_minute()
    {
        var options = new JNotes.Web.Mcp.McpRateLimitOptions();

        Assert.Equal(10, options.WriteBurst);
        Assert.Equal(1, options.WriteRefillPerPeriod);
        Assert.Equal(TimeSpan.FromSeconds(6), options.WriteRefillPeriod);
    }

    [Fact]
    public async Task A_write_tool_call_spends_the_read_budget_too_and_is_a_429_once_it_is_gone()
    {
        var client = await NewTokenClientAsync(); // a Read token: the call is refused by scope, but it was still a request

        for (var i = 0; i < ApiAppFixtureTinyMcpRateLimit.Burst; i++)
        {
            var refusedByScope = await client.CallToolAsync("add_tags", new { id = Guid.NewGuid(), tags = new[] { "x" } });
            Assert.True(refusedByScope.IsError);
        }

        var response = await client.PostRequestAsync("tools/call", new { name = "create_note", arguments = new { title = "t" } });

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.NotEmpty(response.Headers.GetValues("Retry-After"));
    }

    [Fact]
    public async Task A_token_past_its_budget_gets_429_with_Retry_After_while_another_token_is_unaffected()
    {
        var limited = await NewTokenClientAsync();
        var other = await NewTokenClientAsync();

        for (var i = 0; i < ApiAppFixtureTinyMcpRateLimit.Burst; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await limited.PostRequestAsync("tools/list")).StatusCode);
        }

        var refused = await limited.PostRequestAsync("tools/list");
        var again = await limited.PostRequestAsync("tools/call", new { name = "list_tags", arguments = new { } });

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, again.StatusCode);
        var retryAfter = Assert.Single(refused.Headers.GetValues("Retry-After"));
        Assert.True(int.Parse(retryAfter, System.Globalization.CultureInfo.InvariantCulture) >= 1);
        Assert.Contains("no-store", refused.Headers.CacheControl?.ToString());
        Assert.DoesNotContain("<html", await refused.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Token B has its own bucket.
        Assert.Equal(HttpStatusCode.OK, (await other.PostRequestAsync("tools/list")).StatusCode);
    }

    [Fact]
    public async Task Requests_that_do_not_authenticate_are_401_and_consume_no_token_budget()
    {
        var client = await NewTokenClientAsync();
        var anonymous = new McpTestClient(app.CreateClient(), bearer: null);

        // A flood far past the budget of anything: each is 401 (never 429), because limiting needs a token and a token needs authentication.
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostRequestAsync("tools/list")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostRequestAsync("tools/list", bearerOverride: $"jnt_flood{i}", useBearerOverride: true)).StatusCode);
        }

        // The real token still has its whole budget.
        for (var i = 0; i < ApiAppFixtureTinyMcpRateLimit.Burst; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostRequestAsync("tools/list")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostRequestAsync("tools/list")).StatusCode);
    }

    [Fact]
    public async Task The_mcp_budget_does_not_touch_the_rest_of_the_app()
    {
        var user = await app.CreateThrowawayUserAsync();
        var token = await McpTestClient.CreateTokenAsync(app, user);
        var mcp = new McpTestClient(app.CreateClient(), token.Secret);
        for (var i = 0; i < ApiAppFixtureTinyMcpRateLimit.Burst + 2; i++)
        {
            await mcp.PostRequestAsync("tools/list");
        }

        var web = await ApiTestClient.SignInAsync(app, user);
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await web.GetAsync("/api/notes")).StatusCode);
        }
    }
}
