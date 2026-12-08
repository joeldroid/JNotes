using System.Net;
using System.Text;
using System.Text.Json;
using JNotes.ApiTests.Infrastructure;
using JNotes.Core.Data;
using JNotes.Web.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace JNotes.ApiTests;

/// <summary>
/// The <c>/mcp</c> endpoint end to end over TestServer: authentication (bearer only), headers, the four read-only tools and
/// that every tool runs as the token's user. Each test makes its own throwaway users, so list counts are exact.
/// </summary>
[Collection(ApiCollection.Name)]
public class McpEndpointTests(ApiAppFixture app)
{
    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..10];

    private sealed record Agent(ApiUser User, ApiTestClient Web, McpTestClient Mcp, CreatedApiToken Token);

    private async Task<Agent> NewAgentAsync(ApiTokenScope scope = ApiTokenScope.Read, ApiUser? user = null)
    {
        user ??= await app.CreateThrowawayUserAsync();
        var web = await ApiTestClient.SignInAsync(app, user);
        var created = await McpTestClient.CreateTokenAsync(app, user, scope);
        return new Agent(user, web, new McpTestClient(app.CreateClient(), created.Secret), created);
    }

    private static IReadOnlyList<Guid> Ids(JsonElement page) =>
        [.. page.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("id").GetGuid())];

    private void AssertNoServerErrorsSince(int mark) =>
        Assert.DoesNotContain(app.Logs.Records.Skip(mark), r => r.Level >= LogLevel.Error);

    // ---- handshake and tool list ----

    [Fact]
    public async Task Initialize_reports_the_product_version()
    {
        var agent = await NewAgentAsync();

        var server = (await agent.Mcp.InitializeAsync()).GetProperty("result").GetProperty("serverInfo");

        Assert.Equal("jnotes", server.GetProperty("name").GetString());
        Assert.Equal("JNotes", server.GetProperty("title").GetString());
        Assert.Equal("0.0.0-dev", server.GetProperty("version").GetString()); // Directory.Build.props; no commit suffix
    }

    [Fact]
    public async Task Initialize_and_tools_list_show_the_four_read_only_tools_the_write_tools_and_the_instructions()
    {
        var agent = await NewAgentAsync();

        var init = await agent.Mcp.InitializeAsync();
        var instructions = init.GetProperty("result").GetProperty("instructions").GetString()!;
        var list = await agent.Mcp.RequestAsync("tools/list");

        Assert.Contains("untrusted", instructions, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("list_tags", instructions);
        Assert.Contains("read/write token", instructions);
        Assert.Contains("replace_note_body", instructions);
        var allTools = list.GetProperty("result").GetProperty("tools").EnumerateArray().ToList();
        Assert.Equal(
            [
                "add_tags", "append_to_note", "create_note", "get_note", "list_tags", "list_untagged_notes",
                "remove_tags", "replace_note_body", "search_notes", "set_title",
            ],
            allTools.Select(t => t.GetProperty("name").GetString()!).Order(StringComparer.Ordinal));
        var tools = allTools.Where(t => t.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()).ToList();
        Assert.Equal(4, tools.Count); // the write tools are covered by McpWriteToolsTests
        foreach (var tool in tools)
        {
            var annotations = tool.GetProperty("annotations");
            Assert.True(annotations.GetProperty("readOnlyHint").GetBoolean());
            Assert.False(annotations.GetProperty("destructiveHint").GetBoolean());
            Assert.False(annotations.GetProperty("openWorldHint").GetBoolean());
        }

        foreach (var name in new[] { "search_notes", "get_note", "list_untagged_notes", "list_tags" })
        {
            var description = tools.Single(t => t.GetProperty("name").GetString() == name).GetProperty("description").GetString()!;
            Assert.Contains("untrusted", description, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task The_search_schema_has_defaults_for_the_optional_arguments()
    {
        var agent = await NewAgentAsync();

        var list = await agent.Mcp.RequestAsync("tools/list");
        var search = list.GetProperty("result").GetProperty("tools").EnumerateArray().Single(t => t.GetProperty("name").GetString() == "search_notes");
        var schema = search.GetProperty("inputSchema");

        Assert.False(schema.TryGetProperty("required", out var required) && required.GetArrayLength() > 0);
        Assert.Equal(20, schema.GetProperty("properties").GetProperty("limit").GetProperty("default").GetInt32());
        Assert.False(schema.GetProperty("properties").GetProperty("includeShared").GetProperty("default").GetBoolean());
    }

    [Fact]
    public async Task Both_scopes_can_use_the_read_tools()
    {
        var read = await NewAgentAsync(ApiTokenScope.Read);
        var readWrite = await NewAgentAsync(ApiTokenScope.ReadWrite);
        var title = Unique("scopes-");
        await read.Web.CreateNoteAsync(title);
        await readWrite.Web.CreateNoteAsync(title);

        foreach (var agent in new[] { read, readWrite })
        {
            var result = await agent.Mcp.CallToolAsync("search_notes", new { query = title });
            Assert.False(result.IsError);
            Assert.Single(result.Json.GetProperty("notes").EnumerateArray());
        }
    }

    // ---- authentication ----

    [Fact]
    public async Task A_missing_malformed_unknown_expired_or_revoked_token_is_401_with_WWW_Authenticate_Bearer()
    {
        var expired = await NewAgentAsync();
        var revoked = await NewAgentAsync();
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<JNotesDbContext>>().CreateDbContextAsync())
        {
            await db.ApiTokens.Where(t => t.Id == expired.Token.Token.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTimeOffset.UtcNow.AddDays(-1)));
        }

        var revoke = await revoked.Web.SendAsync(HttpMethod.Delete, $"/api/account/tokens/{revoked.Token.Token.Id}");
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        var anonymous = new McpTestClient(app.CreateClient(), bearer: null);
        var attempts = new[]
        {
            await anonymous.PostRequestAsync("tools/list"),
            await anonymous.PostRequestAsync("tools/list", bearerOverride: "not-a-token", useBearerOverride: true),
            await anonymous.PostRequestAsync("tools/list", bearerOverride: "jnt_0123456789012345678901234567890123456789012", useBearerOverride: true),
            await expired.Mcp.PostRequestAsync("tools/list"),
            await revoked.Mcp.PostRequestAsync("tools/list"),
        };

        foreach (var response in attempts)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
            Assert.Null(response.Headers.Location);
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        }
    }

    [Fact]
    public async Task A_session_cookie_does_not_authenticate_mcp()
    {
        var user = await app.CreateThrowawayUserAsync();
        var signedIn = await ApiTestClient.SignInAsync(app, user); // its HttpClient carries the real auth cookie
        var cookieOnly = new McpTestClient(signedIn.Http, bearer: null);

        var response = await cookieOnly.PostRequestAsync("tools/list");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task A_token_does_not_authenticate_api_even_next_to_mcp_working()
    {
        var agent = await NewAgentAsync();
        Assert.Equal(HttpStatusCode.OK, (await agent.Mcp.PostRequestAsync("tools/list")).StatusCode);

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/notes");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + agent.Token.Secret);
        using var http = app.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Responses_are_never_cacheable_and_a_missing_Accept_header_is_a_plain_406_not_the_html_not_found_page()
    {
        var agent = await NewAgentAsync();

        var ok = await agent.Mcp.PostRequestAsync("tools/list");
        var noAccept = await agent.Mcp.PostRawAsync(McpTestClient.Envelope("tools/list", null, 1), includeAccept: false);

        Assert.Contains("no-store", ok.Headers.CacheControl?.ToString());
        Assert.Equal(HttpStatusCode.NotAcceptable, noAccept.StatusCode);
        Assert.DoesNotContain("<html", await noAccept.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no-store", noAccept.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task An_unknown_tool_is_a_protocol_error_and_GET_is_not_allowed_in_stateless_mode()
    {
        var agent = await NewAgentAsync();

        var message = await agent.Mcp.RequestAsync("tools/call", new { name = "delete_everything", arguments = new { } });
        var get = new HttpRequestMessage(HttpMethod.Get, "/mcp");
        get.Headers.TryAddWithoutValidation("Authorization", "Bearer " + agent.Token.Secret);
        get.Headers.TryAddWithoutValidation("Accept", "text/event-stream");
        var getResponse = await agent.Mcp.Http.SendAsync(get);

        Assert.Equal(-32602, message.GetProperty("error").GetProperty("code").GetInt32());
        // No standalone SSE stream in stateless mode: the GET maps to nothing (the SDK answers 405, or the router 404).
        Assert.Contains(getResponse.StatusCode, new[] { HttpStatusCode.MethodNotAllowed, HttpStatusCode.NotFound });
    }

    // ---- search_notes ----

    [Fact]
    public async Task Search_returns_only_the_token_owners_notes_and_pages_with_hasMore_and_nextOffset()
    {
        var alice = await NewAgentAsync();
        var bob = await NewAgentAsync();
        var token = Unique("page");
        var created = new List<Guid>();
        foreach (var i in Enumerable.Range(0, 5))
        {
            await Task.Delay(15);
            created.Add((await alice.Web.CreateNoteAsync($"{token} alice {i}", "body", "t")).Id);
        }

        var bobs = await bob.Web.CreateNoteAsync($"{token} bob");
        created.Reverse(); // newest first

        var first = (await alice.Mcp.CallToolAsync("search_notes", new { query = token, limit = 2 })).Json;
        var second = (await alice.Mcp.CallToolAsync("search_notes", new { query = token, limit = 2, offset = first.GetProperty("nextOffset").GetInt32() })).Json;
        var third = (await alice.Mcp.CallToolAsync("search_notes", new { query = token, limit = 2, offset = second.GetProperty("nextOffset").GetInt32() })).Json;

        Assert.Equal(created.Take(2), Ids(first));
        Assert.True(first.GetProperty("hasMore").GetBoolean());
        Assert.Equal(2, first.GetProperty("nextOffset").GetInt32());
        Assert.Equal(created.Skip(2).Take(2), Ids(second));
        Assert.True(second.GetProperty("hasMore").GetBoolean());
        Assert.Equal(created.Skip(4), Ids(third));
        Assert.False(third.GetProperty("hasMore").GetBoolean());
        Assert.Equal(JsonValueKind.Null, third.GetProperty("nextOffset").ValueKind);
        Assert.DoesNotContain(bobs.Id, created);

        var all = (await alice.Mcp.CallToolAsync("search_notes", new { limit = 50 })).Json;
        Assert.DoesNotContain(bobs.Id, Ids(all));
        var row = all.GetProperty("notes").EnumerateArray().First();
        Assert.True(row.GetProperty("owned").GetBoolean());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("sharedBy").ValueKind);
        Assert.False(row.TryGetProperty("body", out _));
    }

    [Fact]
    public async Task Search_filters_by_text_and_exact_tag_and_both_together()
    {
        var agent = await NewAgentAsync();
        var token = Unique("filter");
        var both = await agent.Web.CreateNoteAsync($"{token} one", "x", "alpha");
        await agent.Web.CreateNoteAsync($"{token} two", "x", "beta");
        await agent.Web.CreateNoteAsync(Unique("other-"), "x", "alpha");

        var byText = (await agent.Mcp.CallToolAsync("search_notes", new { query = token })).Json;
        var byTag = (await agent.Mcp.CallToolAsync("search_notes", new { tag = "alpha" })).Json;
        var byBoth = (await agent.Mcp.CallToolAsync("search_notes", new { query = token, tag = "alpha" })).Json;
        var wrongCase = (await agent.Mcp.CallToolAsync("search_notes", new { tag = "ALPHA" })).Json;

        Assert.Equal(2, Ids(byText).Count);
        Assert.Equal(2, Ids(byTag).Count);
        Assert.Equal(both.Id, Assert.Single(Ids(byBoth)));
        Assert.Empty(Ids(wrongCase));
    }

    [Fact]
    public async Task Shared_notes_appear_only_with_includeShared_and_are_marked()
    {
        var owner = await NewAgentAsync();
        var recipient = await NewAgentAsync();
        var token = Unique("sharing");
        var shared = await owner.Web.CreateNoteAsync($"{token} shared", "x");
        await owner.Web.ShareAsync(shared.Id, recipient.User, NoteSharePermission.Read);
        var own = await recipient.Web.CreateNoteAsync($"{token} mine", "x");

        var withoutShared = (await recipient.Mcp.CallToolAsync("search_notes", new { query = token })).Json;
        var withShared = (await recipient.Mcp.CallToolAsync("search_notes", new { query = token, includeShared = true })).Json;

        Assert.Equal(own.Id, Assert.Single(Ids(withoutShared)));
        Assert.Equal([own.Id, shared.Id], Ids(withShared));
        var rows = withShared.GetProperty("notes").EnumerateArray().ToDictionary(n => n.GetProperty("id").GetGuid());
        Assert.True(rows[own.Id].GetProperty("owned").GetBoolean());
        Assert.False(rows[shared.Id].GetProperty("owned").GetBoolean());
        Assert.Contains(owner.User.Username, rows[shared.Id].GetProperty("sharedBy").GetString());

        // Paging with includeShared=false counts only own notes (the scope is applied in SQL).
        var page = (await recipient.Mcp.CallToolAsync("search_notes", new { query = token, limit = 1 })).Json;
        Assert.False(page.GetProperty("hasMore").GetBoolean());
    }

    [Fact]
    public async Task Search_limit_is_clamped_and_a_negative_offset_is_a_tool_error()
    {
        var agent = await NewAgentAsync();
        var token = Unique("clamp");
        foreach (var i in Enumerable.Range(0, 55))
        {
            await agent.Web.CreateNoteAsync($"{token} {i}");
        }

        var mark = app.Logs.Records.Count;
        var huge = (await agent.Mcp.CallToolAsync("search_notes", new { query = token, limit = 1000 })).Json;
        var zero = (await agent.Mcp.CallToolAsync("search_notes", new { query = token, limit = 0 })).Json;
        var negative = await agent.Mcp.CallToolAsync("search_notes", new { offset = -1 });

        Assert.Equal(50, Ids(huge).Count);
        Assert.True(huge.GetProperty("hasMore").GetBoolean());
        Assert.Equal(50, huge.GetProperty("nextOffset").GetInt32());
        Assert.Single(Ids(zero));
        Assert.True(negative.IsError);
        Assert.Contains("offset", negative.Text);
        AssertNoServerErrorsSince(mark);
    }

    // ---- list_untagged_notes ----

    [Fact]
    public async Task Untagged_listing_follows_the_sidebars_rule_and_leaves_out_tagged_and_shared_notes()
    {
        var owner = await NewAgentAsync();
        var agent = await NewAgentAsync();
        var token = Unique("untagged");
        var none = await agent.Web.CreateNoteAsync($"{token} none");
        var blank = await agent.Web.CreateNoteAsync($"{token} blank", "x", "   ");
        var slash = await agent.Web.CreateNoteAsync($"{token} slash", "x", "/", " / ");
        var tagged = await agent.Web.CreateNoteAsync($"{token} tagged", "x", "Work");
        var mixed = await agent.Web.CreateNoteAsync($"{token} mixed", "x", " ", "work/Plans");
        var shared = await owner.Web.CreateNoteAsync($"{token} shared by owner");
        await owner.Web.ShareAsync(shared.Id, agent.User, NoteSharePermission.Read);

        var result = (await agent.Mcp.CallToolAsync("list_untagged_notes", new { limit = 50 })).Json;

        var own = await ApiTestClient.ReadAsync<IReadOnlyList<NoteSummary>>(await agent.Web.GetAsync("/api/notes?scope=Own"));
        var rule = TagTree.UntaggedNotes(own).Select(n => n.Id).ToList();
        Assert.Equal(rule, Ids(result)); // same set, same (newest-first) order as the tree
        Assert.Equal(TagTree.Build(own).Untagged.Select(n => n.Id).Order(), Ids(result).Order());
        Assert.Equal(new[] { slash.Id, blank.Id, none.Id }.Order(), Ids(result).Order());
        Assert.DoesNotContain(tagged.Id, Ids(result));
        Assert.DoesNotContain(mixed.Id, Ids(result));
        Assert.DoesNotContain(shared.Id, Ids(result));
        Assert.All(result.GetProperty("notes").EnumerateArray(), n => Assert.True(n.GetProperty("owned").GetBoolean()));
    }

    [Fact]
    public async Task Untagged_listing_pages_in_memory_with_the_same_paging_fields()
    {
        var agent = await NewAgentAsync();
        var ids = new List<Guid>();
        foreach (var i in Enumerable.Range(0, 5))
        {
            await Task.Delay(15);
            ids.Add((await agent.Web.CreateNoteAsync($"untagged page {i}")).Id);
        }

        ids.Reverse();
        var first = (await agent.Mcp.CallToolAsync("list_untagged_notes", new { limit = 2 })).Json;
        var last = (await agent.Mcp.CallToolAsync("list_untagged_notes", new { limit = 2, offset = 4 })).Json;
        var bad = await agent.Mcp.CallToolAsync("list_untagged_notes", new { offset = -3 });

        Assert.Equal(ids.Take(2), Ids(first));
        Assert.True(first.GetProperty("hasMore").GetBoolean());
        Assert.Equal(2, first.GetProperty("nextOffset").GetInt32());
        Assert.Equal(ids.Skip(4), Ids(last));
        Assert.False(last.GetProperty("hasMore").GetBoolean());
        Assert.True(bad.IsError);
    }

    // ---- get_note ----

    [Fact]
    public async Task Get_note_returns_the_note_with_owner_access_and_dates()
    {
        var agent = await NewAgentAsync();
        var note = await agent.Web.CreateNoteAsync("Readable", "# Heading\n\ntext", "x", "y/z");

        var result = await agent.Mcp.CallToolAsync("get_note", new { id = note.Id });

        Assert.False(result.IsError);
        var json = result.Json;
        Assert.Equal(note.Id, json.GetProperty("id").GetGuid());
        Assert.Equal("Readable", json.GetProperty("title").GetString());
        Assert.Equal("# Heading\n\ntext", json.GetProperty("body").GetString());
        Assert.Equal(["x", "y/z"], json.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal("owner", json.GetProperty("access").GetString());
        Assert.True(json.GetProperty("owned").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("sharedBy").ValueKind);
        Assert.False(json.GetProperty("truncated").GetBoolean());
        Assert.Equal("# Heading\n\ntext".Length, json.GetProperty("totalLength").GetInt32());
        // The created note was built in memory (the clock's own resolution: 100 ns ticks on Linux); the file keeps what it was
        // written with, so compare to the millisecond rather than depending on the OS clock.
        Assert.True(Math.Abs((note.CreatedAt - json.GetProperty("createdAt").GetDateTimeOffset()).TotalMilliseconds) < 1);
        Assert.True(Math.Abs((note.UpdatedAt - json.GetProperty("updatedAt").GetDateTimeOffset()).TotalMilliseconds) < 1);
    }

    [Theory]
    [InlineData(NoteSharePermission.Read, "read")]
    [InlineData(NoteSharePermission.Edit, "edit")]
    public async Task Get_note_reads_a_shared_note_with_the_recipients_access(NoteSharePermission permission, string expected)
    {
        var owner = await NewAgentAsync();
        var recipient = await NewAgentAsync();
        var note = await owner.Web.CreateNoteAsync("Shared one", "shared body");
        await owner.Web.ShareAsync(note.Id, recipient.User, permission);

        var json = (await recipient.Mcp.CallToolAsync("get_note", new { id = note.Id })).Json;

        Assert.Equal(expected, json.GetProperty("access").GetString());
        Assert.False(json.GetProperty("owned").GetBoolean());
        Assert.Contains(owner.User.Username, json.GetProperty("sharedBy").GetString());
        Assert.Equal("shared body", json.GetProperty("body").GetString());
    }

    [Fact]
    public async Task A_foreign_unshared_note_a_random_id_and_a_malformed_id_all_get_the_same_not_found_answer_without_error_logs()
    {
        var alice = await NewAgentAsync();
        var bob = await NewAgentAsync();
        var bobsNote = await bob.Web.CreateNoteAsync("Bob's secret title", "bob's secret body");
        var mark = app.Logs.Records.Count;

        var foreign = await alice.Mcp.CallToolAsync("get_note", new { id = bobsNote.Id });
        var random = await alice.Mcp.CallToolAsync("get_note", new { id = Guid.NewGuid() });
        var malformed = await alice.Mcp.CallToolAsync("get_note", new { id = "not-a-guid" });

        foreach (var result in new[] { foreign, random, malformed })
        {
            Assert.True(result.IsError);
            Assert.Equal(McpErrors.NoteNotFoundMessage, result.Text);
        }

        Assert.DoesNotContain("secret", foreign.Text);
        AssertNoServerErrorsSince(mark);
    }

    [Fact]
    public async Task A_note_trashed_after_sharing_is_not_found_for_the_recipient()
    {
        var owner = await NewAgentAsync();
        var recipient = await NewAgentAsync();
        var note = await owner.Web.CreateNoteAsync("Soon trashed", "x");
        await owner.Web.ShareAsync(note.Id, recipient.User, NoteSharePermission.Read);
        Assert.False((await recipient.Mcp.CallToolAsync("get_note", new { id = note.Id })).IsError);

        await owner.Web.SendAsync(HttpMethod.Delete, $"/api/notes/{note.Id}");

        var result = await recipient.Mcp.CallToolAsync("get_note", new { id = note.Id });
        Assert.True(result.IsError);
        Assert.Equal(McpErrors.NoteNotFoundMessage, result.Text);
    }

    [Fact]
    public async Task A_long_body_is_cut_at_the_cap_and_flagged()
    {
        var agent = await NewAgentAsync();
        var body = new string('a', NoteTools.MaxBodyCharacters) + "TAIL";
        var note = await agent.Web.CreateNoteAsync("Huge", body);
        var exact = await agent.Web.CreateNoteAsync("Exactly at the cap", new string('b', NoteTools.MaxBodyCharacters));

        var cut = (await agent.Mcp.CallToolAsync("get_note", new { id = note.Id })).Json;
        var whole = (await agent.Mcp.CallToolAsync("get_note", new { id = exact.Id })).Json;

        Assert.True(cut.GetProperty("truncated").GetBoolean());
        Assert.Equal(NoteTools.MaxBodyCharacters, cut.GetProperty("body").GetString()!.Length);
        Assert.DoesNotContain("TAIL", cut.GetProperty("body").GetString());
        Assert.Equal(body.Length, cut.GetProperty("totalLength").GetInt32());
        Assert.False(whole.GetProperty("truncated").GetBoolean());
        Assert.Equal(NoteTools.MaxBodyCharacters, whole.GetProperty("body").GetString()!.Length);
    }

    [Fact]
    public void The_cut_never_splits_a_surrogate_pair()
    {
        var text = new string('a', 9) + "\U0001F600" + "tail"; // a high surrogate at index 9, its low one at 10

        Assert.Equal(9, NoteTools.CutPoint(text, 10));
        Assert.Equal(11, NoteTools.CutPoint(text, 11));
        Assert.Equal(5, NoteTools.CutPoint(text, 5));
        Assert.Equal(text.Length, NoteTools.CutPoint(text, text.Length));
    }

    // ---- list_tags ----

    [Fact]
    public async Task List_tags_returns_only_the_callers_own_tags()
    {
        var owner = await NewAgentAsync();
        var agent = await NewAgentAsync();
        var mine = Unique("mine-");
        var theirs = Unique("theirs-");
        await agent.Web.CreateNoteAsync("t1", "x", mine, "shared/path");
        var shared = await owner.Web.CreateNoteAsync("t2", "x", theirs);
        await owner.Web.ShareAsync(shared.Id, agent.User, NoteSharePermission.Read);

        var tags = (await agent.Mcp.CallToolAsync("list_tags")).Json.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToList();

        Assert.Equal(new[] { mine, "shared/path" }.Order(StringComparer.Ordinal), tags);
    }

    [Fact]
    public async Task List_tags_leaves_out_tags_with_no_usable_segment()
    {
        var agent = await NewAgentAsync();
        var real = Unique("real-");
        await agent.Web.CreateNoteAsync("t1", "x", real, "/", "   ", " / / ");

        var tags = (await agent.Mcp.CallToolAsync("list_tags")).Json.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToList();

        Assert.Equal(new[] { real }, tags);
    }

    // ---- who the tools run as ----

    [Fact]
    public async Task Concurrent_requests_from_two_users_each_see_only_their_own_notes()
    {
        var alice = await NewAgentAsync();
        var bob = await NewAgentAsync();
        var aliceTitle = Unique("alice-only-");
        var bobTitle = Unique("bob-only-");
        var aliceNote = await alice.Web.CreateNoteAsync(aliceTitle, "alice body", Unique("atag-"));
        var bobNote = await bob.Web.CreateNoteAsync(bobTitle, "bob body", Unique("btag-"));

        var calls = Enumerable.Range(0, 12).SelectMany(_ => new[]
        {
            Task.Run(async () => (Who: "alice", Result: (await alice.Mcp.CallToolAsync("search_notes", new { limit = 50 })).Json)),
            Task.Run(async () => (Who: "bob", Result: (await bob.Mcp.CallToolAsync("search_notes", new { limit = 50 })).Json)),
            Task.Run(async () => (Who: "alice-get", Result: (await alice.Mcp.CallToolAsync("get_note", new { id = aliceNote.Id })).Json)),
            Task.Run(async () => (Who: "bob-get", Result: (await bob.Mcp.CallToolAsync("get_note", new { id = bobNote.Id })).Json)),
        }).ToList();
        var results = await Task.WhenAll(calls);

        foreach (var (who, result) in results)
        {
            switch (who)
            {
                case "alice":
                    Assert.Equal([aliceNote.Id], Ids(result));
                    break;
                case "bob":
                    Assert.Equal([bobNote.Id], Ids(result));
                    break;
                case "alice-get":
                    Assert.Equal(aliceTitle, result.GetProperty("title").GetString());
                    break;
                default:
                    Assert.Equal(bobTitle, result.GetProperty("title").GetString());
                    break;
            }
        }

        // Alice's token asking for Bob's id is just "not found".
        Assert.True((await alice.Mcp.CallToolAsync("get_note", new { id = bobNote.Id })).IsError);
    }

    [Fact]
    public async Task A_bearer_token_for_a_deleted_user_stops_working_at_once()
    {
        var agent = await NewAgentAsync();
        Assert.Equal(HttpStatusCode.OK, (await agent.Mcp.PostRequestAsync("tools/list")).StatusCode);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<JNotes.Core.Users.IUserManagementService>().DeleteUserAsync(agent.User.Id, app.Admin.Id);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.Mcp.PostRequestAsync("tools/list")).StatusCode);
    }

    // ---- logging ----

    [Fact]
    public async Task Nothing_the_tools_handle_is_ever_logged()
    {
        var agent = await NewAgentAsync();
        var title = Unique("LOGTITLE");
        var body = Unique("LOGBODY");
        var search = Unique("LOGSEARCH");
        var tag = Unique("LOGTAG");
        var note = await agent.Web.CreateNoteAsync(title, body + " " + search, tag);

        await agent.Mcp.CallToolAsync("search_notes", new { query = search, tag });
        await agent.Mcp.CallToolAsync("get_note", new { id = note.Id });
        await agent.Mcp.CallToolAsync("get_note", new { id = "garbage-" + search });
        await agent.Mcp.CallToolAsync("list_tags");
        await agent.Mcp.CallToolAsync("list_untagged_notes");
        await agent.Mcp.PostRequestAsync("tools/list", bearerOverride: "jnt_" + search, useBearerOverride: true);

        // The SDK's chatty lower levels (which can carry request content) are configured off.
        Assert.DoesNotContain(app.Logs.Records, r => r.Category.StartsWith("ModelContextProtocol", StringComparison.Ordinal) && r.Level < LogLevel.Warning);

        var logged = string.Join('\n', app.Logs.Records.Select(r => r.Message));
        foreach (var secret in new[] { title, body, search, tag, agent.Token.Secret })
        {
            Assert.DoesNotContain(secret, logged);
        }
    }

    [Fact]
    public async Task A_damaged_note_file_is_a_deliberate_tool_error_not_an_error_log()
    {
        var agent = await NewAgentAsync();
        var note = await agent.Web.CreateNoteAsync("Soon damaged", "x");
        await File.WriteAllTextAsync(Path.Combine(app.NotesPath, agent.User.Id.ToString(), $"{note.Id}.md"), "no front matter at all");
        var mark = app.Logs.Records.Count;

        var result = await agent.Mcp.CallToolAsync("get_note", new { id = note.Id });

        Assert.True(result.IsError);
        Assert.Contains("damaged", result.Text);
        AssertNoServerErrorsSince(mark);
    }

    [Fact]
    public async Task An_unexpected_failure_is_answered_generically_and_logged_without_its_message_or_the_exception()
    {
        var accessor = new Microsoft.AspNetCore.Http.HttpContextAccessor(); // no HttpContext: the ids are logged as unknown
        var provider = new RecordingLoggerProvider();

        var result = await McpErrors.RunAsync<int>(
            "search_notes",
            new McpCaller(accessor),
            provider.CreateLogger("test"),
            () => throw new InvalidOperationException("secret note text in the message"));

        Assert.True(result.IsError);
        Assert.DoesNotContain("secret", ((ModelContextProtocol.Protocol.TextContentBlock)result.Content[0]).Text);
        var logged = Assert.Single(provider.Records);
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Contains("System.InvalidOperationException", logged.Message);
        Assert.DoesNotContain("secret", logged.Message);
    }

    // ---- the SDK's own client ----

    [Fact]
    public async Task The_SDKs_own_client_can_connect_list_tools_search_and_read()
    {
        var agent = await NewAgentAsync();
        var title = Unique("sdk-");
        var note = await agent.Web.CreateNoteAsync(title, "sdk body", "sdk-tag");
        using var http = app.CreateClient();
        http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer " + agent.Token.Secret);
        await using var transport = new ModelContextProtocol.Client.HttpClientTransport(
            new ModelContextProtocol.Client.HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost/mcp"),
                TransportMode = ModelContextProtocol.Client.HttpTransportMode.StreamableHttp,
            },
            http,
            ownsHttpClient: false);
        await using var client = await ModelContextProtocol.Client.McpClient.CreateAsync(transport);

        var tools = await client.ListToolsAsync();
        var searched = await client.CallToolAsync("search_notes", new Dictionary<string, object?> { ["query"] = title });
        var read = await client.CallToolAsync("get_note", new Dictionary<string, object?> { ["id"] = note.Id.ToString() });

        Assert.Equal(10, tools.Count);
        Assert.Contains("untrusted", client.ServerInstructions ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(true, searched.IsError);
        Assert.Contains(title, ((ModelContextProtocol.Protocol.TextContentBlock)searched.Content[0]).Text);
        Assert.Contains("sdk body", ((ModelContextProtocol.Protocol.TextContentBlock)read.Content[0]).Text);
    }
}
