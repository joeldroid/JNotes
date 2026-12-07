using System.Text.Json;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;
using JNotes.Web.Mcp;
using Microsoft.Extensions.Logging;

namespace JNotes.ApiTests;

/// <summary>
/// The six write tools of <c>/mcp</c> end to end over TestServer: the token's scope, that each tool changes exactly what it says
/// on the token owner's own notes and nothing else, the stale-replace guard, refusal of a non-canonical file, and that nothing an
/// agent writes (or tries to) reaches another user's data or the logs. Each test makes its own throwaway users.
/// </summary>
[Collection(ApiCollection.Name)]
public class McpWriteToolsTests(ApiAppFixture app)
{
    private const string ReadOnlyMessage = "This token is read-only. Create a read/write token under My account → Connected agents.";

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..10];

    private sealed record Agent(ApiUser User, ApiTestClient Web, McpTestClient Mcp, CreatedApiToken Token);

    private async Task<Agent> NewAgentAsync(ApiTokenScope scope = ApiTokenScope.ReadWrite, ApiUser? user = null)
    {
        user ??= await app.CreateThrowawayUserAsync();
        var web = await ApiTestClient.SignInAsync(app, user);
        var created = await McpTestClient.CreateTokenAsync(app, user, scope);
        return new Agent(user, web, new McpTestClient(app.CreateClient(), created.Secret), created);
    }

    private static IReadOnlyList<string> Tags(JsonElement json) =>
        [.. json.GetProperty("tags").EnumerateArray().Select(t => t.GetString()!)];

    private string NotePath(ApiUser owner, Guid noteId) => Path.Combine(app.NotesPath, owner.Id.ToString(), $"{noteId}.md");

    private void AssertNoServerErrorsSince(int mark) =>
        Assert.DoesNotContain(app.Logs.Records.Skip(mark), r => r.Level >= LogLevel.Error);

    /// <summary>Every write tool with a valid-looking call for <paramref name="id"/>, so one loop can hit them all.</summary>
    private static IEnumerable<(string Tool, object Arguments)> AllWriteCalls(Guid id) =>
    [
        ("create_note", new { title = "should not exist", tags = new[] { "x" }, body = "b" }),
        ("add_tags", new { id, tags = new[] { "agent-added" } }),
        ("remove_tags", new { id, tags = new[] { "keep" } }),
        ("set_title", new { id, title = "Agent renamed" }),
        ("append_to_note", new { id, text = "agent appended" }),
        ("replace_note_body", new { id, body = "agent replaced", expectedUpdatedAt = DateTimeOffset.UtcNow }),
    ];

    // ---- tool list ----

    [Fact]
    public async Task Tools_list_shows_the_six_write_tools_with_honest_annotations_and_the_untrusted_warning()
    {
        var agent = await NewAgentAsync();

        var list = await agent.Mcp.RequestAsync("tools/list");

        var tools = list.GetProperty("result").GetProperty("tools").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);
        Assert.Equal(10, tools.Count);
        // (destructive, idempotent): overwriting or removing is destructive; creating and appending are additive and not idempotent;
        // replace is not idempotent either, because a repeat with the same expectedUpdatedAt is a conflict.
        var expected = new Dictionary<string, (bool Destructive, bool Idempotent)>
        {
            ["create_note"] = (false, false),
            ["add_tags"] = (false, true),
            ["remove_tags"] = (true, true),
            ["set_title"] = (true, true),
            ["append_to_note"] = (false, false),
            ["replace_note_body"] = (true, false),
        };
        foreach (var (name, (destructive, idempotent)) in expected)
        {
            var annotations = tools[name].GetProperty("annotations");
            Assert.False(annotations.GetProperty("readOnlyHint").GetBoolean(), name);
            Assert.Equal(destructive, annotations.GetProperty("destructiveHint").GetBoolean());
            Assert.Equal(idempotent, annotations.GetProperty("idempotentHint").GetBoolean());
            Assert.False(annotations.GetProperty("openWorldHint").GetBoolean());
            var description = tools[name].GetProperty("description").GetString()!;
            Assert.Contains("untrusted", description, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("read/write token", description);
        }

        var replace = tools["replace_note_body"].GetProperty("inputSchema");
        Assert.Contains("expectedUpdatedAt", replace.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
        // No tool can trash, share, purge or administer anything.
        Assert.DoesNotContain(tools.Keys, k => k.Contains("trash") || k.Contains("delete") || k.Contains("share") || k.Contains("purge"));
    }

    // ---- scope ----

    [Fact]
    public async Task A_read_only_token_gets_an_error_from_every_write_tool_and_nothing_changes()
    {
        var agent = await NewAgentAsync(ApiTokenScope.Read);
        var title = Unique("readonly-");
        var note = await agent.Web.CreateNoteAsync(title, "original body", "keep");
        var before = await agent.Web.GetNoteAsync(note.Id);
        var rawBefore = await File.ReadAllBytesAsync(NotePath(agent.User, note.Id));
        var mark = app.Logs.Records.Count;

        foreach (var (tool, arguments) in AllWriteCalls(note.Id))
        {
            var result = await agent.Mcp.CallToolAsync(tool, arguments);

            Assert.True(result.IsError, tool);
            Assert.Equal(ReadOnlyMessage, result.Text);
        }

        var after = await agent.Web.GetNoteAsync(note.Id);
        Assert.Equal(before.Note.Title, after.Note.Title);
        Assert.Equal(before.Note.Tags, after.Note.Tags);
        Assert.Equal(before.Note.Body, after.Note.Body);
        Assert.Equal(before.Note.UpdatedAt, after.Note.UpdatedAt);
        Assert.Equal(rawBefore, await File.ReadAllBytesAsync(NotePath(agent.User, note.Id)));
        var all = (await agent.Mcp.CallToolAsync("search_notes", new { limit = 50 })).Json.GetProperty("notes");
        Assert.Single(all.EnumerateArray()); // create_note created nothing
        Assert.Equal(McpErrors.ReadOnlyTokenMessage, ReadOnlyMessage);
        AssertNoServerErrorsSince(mark);
    }

    [Fact]
    public async Task A_read_only_token_is_refused_before_arguments_are_looked_at()
    {
        var agent = await NewAgentAsync(ApiTokenScope.Read);

        var badId = await agent.Mcp.CallToolAsync("add_tags", new { id = "not-a-guid", tags = new[] { "x" } });
        var tooLong = await agent.Mcp.CallToolAsync("set_title", new { id = Guid.NewGuid(), title = new string('t', 5000) });

        Assert.Equal(ReadOnlyMessage, badId.Text);
        Assert.Equal(ReadOnlyMessage, tooLong.Text);
    }

    // ---- what each tool does ----

    [Fact]
    public async Task Create_note_makes_a_note_in_the_callers_own_notes_that_every_read_path_sees()
    {
        var agent = await NewAgentAsync();
        var title = Unique("created-");

        var result = await agent.Mcp.CallToolAsync("create_note", new { title = "  " + title + "  ", tags = new[] { "Work, home", "work" }, body = "# Hi\r\nthere" });

        Assert.False(result.IsError, result.Text);
        var json = result.Json;
        var id = json.GetProperty("id").GetGuid();
        Assert.Equal(title, json.GetProperty("title").GetString());
        Assert.Equal(["Work", "home"], Tags(json));
        Assert.True(json.GetProperty("changed").GetBoolean());
        var viaApp = await agent.Web.GetNoteAsync(id);
        Assert.Equal(title, viaApp.Note.Title);
        Assert.Equal("# Hi\nthere", viaApp.Note.Body);
        Assert.True(viaApp.Access.IsOwner);
        var viaGet = (await agent.Mcp.CallToolAsync("get_note", new { id })).Json;
        Assert.Equal("# Hi\nthere", viaGet.GetProperty("body").GetString());
        Assert.Equal(json.GetProperty("updatedAt").GetDateTimeOffset(), viaGet.GetProperty("updatedAt").GetDateTimeOffset());
        var viaSearch = (await agent.Mcp.CallToolAsync("search_notes", new { query = title })).Json;
        Assert.Equal(id, Assert.Single(viaSearch.GetProperty("notes").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.True(File.Exists(NotePath(agent.User, id)));
    }

    [Fact]
    public async Task Create_note_without_tags_or_body_makes_an_untagged_note()
    {
        var agent = await NewAgentAsync();

        var result = await agent.Mcp.CallToolAsync("create_note", new { title = Unique("bare-") });

        Assert.False(result.IsError, result.Text);
        var untagged = (await agent.Mcp.CallToolAsync("list_untagged_notes")).Json.GetProperty("notes");
        Assert.Equal(result.Json.GetProperty("id").GetGuid(), Assert.Single(untagged.EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Add_tags_and_remove_tags_change_only_the_tags_and_the_tree_and_search_see_them_at_once()
    {
        var agent = await NewAgentAsync();
        var note = await agent.Web.CreateNoteAsync(Unique("tagme-"), "body stays", "old");

        var added = (await agent.Mcp.CallToolAsync("add_tags", new { id = note.Id, tags = new[] { "Projects/Home", "plans, ideas" } })).Json;
        var again = (await agent.Mcp.CallToolAsync("add_tags", new { id = note.Id, tags = new[] { "projects/home" } })).Json;
        var removed = (await agent.Mcp.CallToolAsync("remove_tags", new { id = note.Id, tags = new[] { "old" } })).Json;
        var absent = (await agent.Mcp.CallToolAsync("remove_tags", new { id = note.Id, tags = new[] { "never-had", "OLD" } })).Json;

        Assert.Equal(["old", "Projects/Home", "plans", "ideas"], Tags(added));
        Assert.True(added.GetProperty("changed").GetBoolean());
        Assert.False(again.GetProperty("changed").GetBoolean());
        Assert.Equal(added.GetProperty("updatedAt").GetDateTimeOffset(), again.GetProperty("updatedAt").GetDateTimeOffset());
        Assert.Equal(["Projects/Home", "plans", "ideas"], Tags(removed));
        Assert.False(absent.GetProperty("changed").GetBoolean());
        var viaApp = await agent.Web.GetNoteAsync(note.Id);
        Assert.Equal(["Projects/Home", "plans", "ideas"], viaApp.Note.Tags);
        Assert.Equal("body stays", viaApp.Note.Body);
        Assert.Equal(note.Title, viaApp.Note.Title);
        var byTag = (await agent.Mcp.CallToolAsync("search_notes", new { tag = "plans" })).Json.GetProperty("notes");
        Assert.Equal(note.Id, Assert.Single(byTag.EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Contains("Projects/Home", (await agent.Mcp.CallToolAsync("list_tags")).Json.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        Assert.DoesNotContain(note.Id, (await agent.Mcp.CallToolAsync("list_untagged_notes")).Json.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task Tagging_a_note_that_had_no_tag_takes_it_out_of_the_untagged_list()
    {
        var agent = await NewAgentAsync();
        var note = await agent.Web.CreateNoteAsync(Unique("untagged-"), "x");
        Assert.Contains(note.Id, (await agent.Mcp.CallToolAsync("list_untagged_notes")).Json.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("id").GetGuid()));

        await agent.Mcp.CallToolAsync("add_tags", new { id = note.Id, tags = new[] { "now-tagged" } });

        Assert.DoesNotContain(note.Id, (await agent.Mcp.CallToolAsync("list_untagged_notes")).Json.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task Set_title_renames_and_leaves_body_and_tags()
    {
        var agent = await NewAgentAsync();
        var note = await agent.Web.CreateNoteAsync(Unique("old-title-"), "the body", "t");
        var newTitle = Unique("new-title-");

        var result = (await agent.Mcp.CallToolAsync("set_title", new { id = note.Id, title = newTitle })).Json;

        Assert.Equal(newTitle, result.GetProperty("title").GetString());
        var viaApp = await agent.Web.GetNoteAsync(note.Id);
        Assert.Equal(newTitle, viaApp.Note.Title);
        Assert.Equal("the body", viaApp.Note.Body);
        Assert.Equal(["t"], viaApp.Note.Tags);
        Assert.Single((await agent.Mcp.CallToolAsync("search_notes", new { query = newTitle })).Json.GetProperty("notes").EnumerateArray());
        Assert.Empty((await agent.Mcp.CallToolAsync("search_notes", new { query = note.Title })).Json.GetProperty("notes").EnumerateArray());
    }

    [Fact]
    public async Task Append_adds_to_the_body_and_the_new_updatedAt_chains_into_a_replace()
    {
        var agent = await NewAgentAsync();
        var needle = Unique("needle-");
        var note = await agent.Web.CreateNoteAsync(Unique("append-"), "first paragraph", "t");

        var appended = (await agent.Mcp.CallToolAsync("append_to_note", new { id = note.Id, text = needle })).Json;

        var viaApp = await agent.Web.GetNoteAsync(note.Id);
        Assert.Equal($"first paragraph\n\n{needle}\n", viaApp.Note.Body);
        Assert.Single((await agent.Mcp.CallToolAsync("search_notes", new { query = needle })).Json.GetProperty("notes").EnumerateArray());
        // What the write returned is what get_note and search_notes report, to the tick, so it can be fed straight to a replace.
        var updatedAt = appended.GetProperty("updatedAt").GetString()!;
        var read = (await agent.Mcp.CallToolAsync("get_note", new { id = note.Id })).Json;
        var listed = (await agent.Mcp.CallToolAsync("search_notes", new { query = needle })).Json.GetProperty("notes").EnumerateArray().Single();
        Assert.Equal(appended.GetProperty("updatedAt").GetDateTimeOffset(), read.GetProperty("updatedAt").GetDateTimeOffset());
        Assert.Equal(appended.GetProperty("updatedAt").GetDateTimeOffset(), listed.GetProperty("updatedAt").GetDateTimeOffset());
        var replaced = await agent.Mcp.CallToolAsync("replace_note_body", new { id = note.Id, body = "all new", expectedUpdatedAt = updatedAt });
        Assert.False(replaced.IsError, replaced.Text);
    }

    [Fact]
    public async Task Replace_with_the_updatedAt_from_get_note_or_from_search_works_and_a_stale_one_is_refused_without_changing_anything()
    {
        var agent = await NewAgentAsync();
        var note = await agent.Web.CreateNoteAsync(Unique("replace-"), "original body", "t");
        var read = (await agent.Mcp.CallToolAsync("get_note", new { id = note.Id })).Json;
        var staleStamp = read.GetProperty("updatedAt").GetString()!;
        var fresh = (await agent.Mcp.CallToolAsync("replace_note_body", new { id = note.Id, body = "first replacement", expectedUpdatedAt = staleStamp })).Json;
        var rawAfterFirst = await File.ReadAllBytesAsync(NotePath(agent.User, note.Id));
        var mark = app.Logs.Records.Count;

        var stale = await agent.Mcp.CallToolAsync("replace_note_body", new { id = note.Id, body = "second replacement", expectedUpdatedAt = staleStamp });

        Assert.True(stale.IsError);
        Assert.Equal("The note changed since you read it; read it again.", stale.Text);
        Assert.Equal(rawAfterFirst, await File.ReadAllBytesAsync(NotePath(agent.User, note.Id)));
        Assert.Equal("first replacement", (await agent.Web.GetNoteAsync(note.Id)).Note.Body);
        AssertNoServerErrorsSince(mark);

        // The index's value (microsecond resolution) is accepted as well as the file's.
        var fromSearch = (await agent.Mcp.CallToolAsync("search_notes", new { query = note.Title })).Json.GetProperty("notes").EnumerateArray().Single().GetProperty("updatedAt").GetString();
        var viaIndex = await agent.Mcp.CallToolAsync("replace_note_body", new { id = note.Id, body = "third replacement", expectedUpdatedAt = fromSearch });
        Assert.False(viaIndex.IsError, viaIndex.Text);
        Assert.Equal("third replacement", (await agent.Web.GetNoteAsync(note.Id)).Note.Body);
        Assert.True(fresh.GetProperty("changed").GetBoolean());
    }

    [Fact]
    public async Task A_replace_after_the_user_edited_the_note_in_the_app_is_refused()
    {
        var agent = await NewAgentAsync();
        var note = await agent.Web.CreateNoteAsync(Unique("raced-"), "body", "t");
        var read = (await agent.Mcp.CallToolAsync("get_note", new { id = note.Id })).Json;
        await Task.Delay(10);
        var typed = await agent.Web.GetNoteAsync(note.Id);
        typed.Note.Body = "user typed this";
        var edited = await agent.Web.SendJsonAsync(HttpMethod.Put, $"/api/notes/{note.Id}", new AutosaveNoteRequest(typed.Note, NoteSaveScope.ContentOnly));
        Assert.True(edited.IsSuccessStatusCode, await edited.Content.ReadAsStringAsync());

        var result = await agent.Mcp.CallToolAsync("replace_note_body", new { id = note.Id, body = "agent overwrite", expectedUpdatedAt = read.GetProperty("updatedAt").GetString() });

        Assert.True(result.IsError);
        Assert.Equal("user typed this", (await agent.Web.GetNoteAsync(note.Id)).Note.Body);
    }

    [Fact]
    public async Task A_malformed_expectedUpdatedAt_is_a_tool_error()
    {
        var agent = await NewAgentAsync();
        var note = await agent.Web.CreateNoteAsync(Unique("badstamp-"), "body");

        var result = await agent.Mcp.CallToolAsync("replace_note_body", new { id = note.Id, body = "x", expectedUpdatedAt = "yesterday-ish" });

        Assert.True(result.IsError);
        Assert.Contains("expectedUpdatedAt", result.Text);
        Assert.Equal("body", (await agent.Web.GetNoteAsync(note.Id)).Note.Body);
    }

    // ---- only your own notes ----

    [Fact]
    public async Task One_users_token_can_never_change_another_users_note_even_one_shared_with_edit_permission()
    {
        var alice = await NewAgentAsync();
        var bob = await NewAgentAsync();
        var bobsPrivate = await bob.Web.CreateNoteAsync(Unique("bob-private-"), "bob private body", "bob-tag");
        var bobsShared = await bob.Web.CreateNoteAsync(Unique("bob-shared-"), "bob shared body", "bob-tag");
        await bob.Web.ShareAsync(bobsShared.Id, alice.User, NoteSharePermission.Edit);
        var trashed = await alice.Web.CreateNoteAsync(Unique("alice-trashed-"), "x", "keep");
        await alice.Web.SendAsync(HttpMethod.Delete, $"/api/notes/{trashed.Id}");
        var rawPrivate = await File.ReadAllBytesAsync(NotePath(bob.User, bobsPrivate.Id));
        var rawShared = await File.ReadAllBytesAsync(NotePath(bob.User, bobsShared.Id));
        var mark = app.Logs.Records.Count;

        // Alice can read the shared note through MCP (access: edit) ...
        Assert.Equal("edit", (await alice.Mcp.CallToolAsync("get_note", new { id = bobsShared.Id })).Json.GetProperty("access").GetString());

        // ... but no write tool will touch it, or Bob's private note, or her own trashed one: all the same "not found".
        foreach (var id in new[] { bobsPrivate.Id, bobsShared.Id, trashed.Id, Guid.NewGuid() })
        {
            foreach (var (tool, arguments) in AllWriteCalls(id).Where(c => c.Tool != "create_note"))
            {
                var result = await alice.Mcp.CallToolAsync(tool, arguments);

                Assert.True(result.IsError, $"{tool} on {id}");
                Assert.Equal(McpErrors.NoteNotFoundMessage, result.Text);
            }
        }

        Assert.Equal(rawPrivate, await File.ReadAllBytesAsync(NotePath(bob.User, bobsPrivate.Id)));
        Assert.Equal(rawShared, await File.ReadAllBytesAsync(NotePath(bob.User, bobsShared.Id)));
        Assert.False(File.Exists(NotePath(alice.User, bobsPrivate.Id)));
        Assert.False(File.Exists(NotePath(alice.User, bobsShared.Id)));
        Assert.False(File.Exists(NotePath(alice.User, trashed.Id)));
        var bobsView = await bob.Web.GetNoteAsync(bobsPrivate.Id);
        Assert.Equal(bobsPrivate.Title, bobsView.Note.Title);
        Assert.Equal(["bob-tag"], bobsView.Note.Tags);
        AssertNoServerErrorsSince(mark);
    }

    [Fact]
    public async Task A_note_created_through_a_token_belongs_to_the_token_owner_only()
    {
        var alice = await NewAgentAsync();
        var bob = await NewAgentAsync();
        var title = Unique("alices-agent-note-");

        var created = (await alice.Mcp.CallToolAsync("create_note", new { title })).Json.GetProperty("id").GetGuid();

        Assert.True(File.Exists(NotePath(alice.User, created)));
        Assert.True((await bob.Mcp.CallToolAsync("get_note", new { id = created })).IsError);
        Assert.Empty((await bob.Mcp.CallToolAsync("search_notes", new { query = title, includeShared = true })).Json.GetProperty("notes").EnumerateArray());
    }

    // ---- refusals ----

    [Fact]
    public async Task A_note_with_non_standard_formatting_is_refused_by_every_write_tool_and_stays_byte_identical()
    {
        var agent = await NewAgentAsync();
        var note = await agent.Web.CreateNoteAsync(Unique("handmade-"), "body", "keep");
        var path = NotePath(agent.User, note.Id);
        await File.WriteAllTextAsync(path, (await File.ReadAllTextAsync(path)).Replace("---\n", "---\naliases: [precious]\n", StringComparison.Ordinal));
        var before = await File.ReadAllBytesAsync(path);
        var mark = app.Logs.Records.Count;

        foreach (var (tool, arguments) in AllWriteCalls(note.Id).Where(c => c.Tool != "create_note"))
        {
            var result = await agent.Mcp.CallToolAsync(tool, arguments);

            Assert.True(result.IsError, tool);
            Assert.Equal("This note has non-standard formatting; edit it in the app.", result.Text);
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        AssertNoServerErrorsSince(mark);
    }

    [Fact]
    public async Task Inputs_over_the_caps_or_malformed_are_tool_errors_that_write_nothing_and_log_no_error()
    {
        var agent = await NewAgentAsync();
        var note = await agent.Web.CreateNoteAsync(Unique("caps-"), "body", "keep");
        var before = await agent.Web.GetNoteAsync(note.Id);
        var mark = app.Logs.Records.Count;
        var tooManyTags = Enumerable.Range(0, 51).Select(i => $"t{i}").ToArray();

        var refused = new[]
        {
            await agent.Mcp.CallToolAsync("create_note", new { title = new string('t', 301) }),
            await agent.Mcp.CallToolAsync("create_note", new { title = "   " }),
            await agent.Mcp.CallToolAsync("create_note", new { title = "ok", tags = tooManyTags }),
            await agent.Mcp.CallToolAsync("create_note", new { title = "ok", body = new string('b', 100_001) }),
            await agent.Mcp.CallToolAsync("add_tags", new { id = note.Id, tags = new[] { new string('a', 101) } }),
            await agent.Mcp.CallToolAsync("add_tags", new { id = note.Id, tags = Array.Empty<string>() }),
            await agent.Mcp.CallToolAsync("add_tags", new { id = "not-a-guid", tags = new[] { "x" } }),
            await agent.Mcp.CallToolAsync("set_title", new { id = note.Id, title = "two\nlines" }),
            await agent.Mcp.CallToolAsync("append_to_note", new { id = note.Id, text = " " }),
            await agent.Mcp.CallToolAsync("replace_note_body", new { id = note.Id, body = new string('b', 100_001), expectedUpdatedAt = before.Note.UpdatedAt }),
        };

        Assert.All(refused, r => Assert.True(r.IsError, r.Text));
        Assert.Equal(McpErrors.NoteNotFoundMessage, refused[6].Text);
        Assert.Contains("title", refused[0].Text);
        var after = await agent.Web.GetNoteAsync(note.Id);
        Assert.Equal(before.Note.Title, after.Note.Title);
        Assert.Equal(before.Note.Body, after.Note.Body);
        Assert.Equal(before.Note.UpdatedAt, after.Note.UpdatedAt);
        Assert.Single((await agent.Mcp.CallToolAsync("search_notes", new { limit = 50 })).Json.GetProperty("notes").EnumerateArray());
        AssertNoServerErrorsSince(mark);
    }

    [Fact]
    public async Task A_note_whose_file_is_locked_is_a_retryable_tool_error_not_an_error_log()
    {
        var agent = await NewAgentAsync();
        var note = await agent.Web.CreateNoteAsync(Unique("locked-"), "body", "t");
        var path = NotePath(agent.User, note.Id);
        var before = await File.ReadAllBytesAsync(path);
        var mark = app.Logs.Records.Count;

        McpToolResult result;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = await agent.Mcp.CallToolAsync("append_to_note", new { id = note.Id, text = "more" });
        }

        Assert.True(result.IsError);
        Assert.Equal(McpErrors.NoteBusyMessage, result.Text);
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        AssertNoServerErrorsSince(mark);
        Assert.False((await agent.Mcp.CallToolAsync("append_to_note", new { id = note.Id, text = "after unlock" })).IsError);
    }

    // ---- logging ----

    [Fact]
    public async Task Nothing_a_write_tool_handles_is_ever_logged_not_even_when_the_call_is_refused()
    {
        var agent = await NewAgentAsync();
        var readOnly = await NewAgentAsync(ApiTokenScope.Read);
        var title = Unique("WRITETITLE");
        var body = Unique("WRITEBODY");
        var tag = Unique("WRITETAG");
        var text = Unique("WRITETEXT");
        var note = await agent.Web.CreateNoteAsync(Unique("WRITEEXISTING"), "existing", "keep");

        await agent.Mcp.CallToolAsync("create_note", new { title, tags = new[] { tag }, body });
        await agent.Mcp.CallToolAsync("add_tags", new { id = note.Id, tags = new[] { tag } });
        await agent.Mcp.CallToolAsync("remove_tags", new { id = note.Id, tags = new[] { tag } });
        await agent.Mcp.CallToolAsync("set_title", new { id = note.Id, title = title + "2" });
        await agent.Mcp.CallToolAsync("append_to_note", new { id = note.Id, text });
        await agent.Mcp.CallToolAsync("replace_note_body", new { id = note.Id, body = body + "2", expectedUpdatedAt = DateTimeOffset.UnixEpoch }); // stale
        await agent.Mcp.CallToolAsync("add_tags", new { id = "garbage-" + tag, tags = new[] { tag } });
        await agent.Mcp.CallToolAsync("append_to_note", new { id = Guid.NewGuid(), text });
        await readOnly.Mcp.CallToolAsync("create_note", new { title = title + "ro", body });

        var logged = string.Join('\n', app.Logs.Records.Select(r => r.Message));
        foreach (var secret in new[] { title, body, tag, text, "WRITEEXISTING", agent.Token.Secret, readOnly.Token.Secret })
        {
            Assert.DoesNotContain(secret, logged);
        }
    }

    // ---- the SDK's own client ----

    [Fact]
    public async Task The_SDKs_own_client_can_call_a_write_tool_with_a_read_write_token()
    {
        var agent = await NewAgentAsync();
        var title = Unique("sdk-write-");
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

        var created = await client.CallToolAsync("create_note", new Dictionary<string, object?> { ["title"] = title, ["tags"] = new[] { "sdk" } });

        Assert.NotEqual(true, created.IsError);
        Assert.Contains(title, ((ModelContextProtocol.Protocol.TextContentBlock)created.Content[0]).Text);
        Assert.Contains("create_note", client.ServerInstructions ?? "");
    }
}
