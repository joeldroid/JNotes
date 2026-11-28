using System.Net;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;

namespace JNotes.ApiTests;

[Collection(ApiCollection.Name)]
public class NotesApiTests(ApiAppFixture app)
{
    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..10];

    private async Task<ApiTestClient> AliceAsync() => await ApiTestClient.SignInAsync(app, app.Alice);

    private async Task<ApiTestClient> BobAsync() => await ApiTestClient.SignInAsync(app, app.Bob);

    private static async Task<IReadOnlyList<NoteSummary>> ListAsync(ApiTestClient client, string query) =>
        await ApiTestClient.ReadAsync<IReadOnlyList<NoteSummary>>(await client.GetAsync("/api/notes" + query));

    [Fact]
    public async Task Create_then_get_returns_the_note_with_owner_access()
    {
        var alice = await AliceAsync();
        var title = Unique("create-");

        var created = await alice.CreateNoteAsync(title, "hello", "one", "two");
        var fetched = await alice.GetNoteAsync(created.Id);

        Assert.Equal(title, fetched.Note.Title);
        Assert.Equal("hello", fetched.Note.Body);
        Assert.Equal(["one", "two"], fetched.Note.Tags);
        Assert.True(fetched.Access.IsOwner);
        Assert.True(fetched.Access.CanEditBody);
    }

    [Fact]
    public async Task Create_with_a_blank_title_is_400_validation()
    {
        var alice = await AliceAsync();

        var response = await alice.SendJsonAsync(HttpMethod.Post, "/api/notes", new CreateNoteRequest("   ", [], "body"));

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Validation, response);
    }

    [Fact]
    public async Task ContentOnly_save_changes_the_body_and_Metadata_save_changes_the_title()
    {
        var alice = await AliceAsync();
        var note = await alice.CreateNoteAsync(Unique("save-"), "before");

        note.Body = "after";
        var contentSaved = await ApiTestClient.ReadAsync<Note>(
            await alice.SendJsonAsync(HttpMethod.Put, $"/api/notes/{note.Id}", new AutosaveNoteRequest(note, NoteSaveScope.ContentOnly)));
        Assert.Equal("after", contentSaved.Body);

        var newTitle = Unique("renamed-");
        contentSaved.Title = newTitle;
        contentSaved.Tags = ["tagged"];
        var metadataSaved = await ApiTestClient.ReadAsync<Note>(
            await alice.SendJsonAsync(HttpMethod.Put, $"/api/notes/{note.Id}", new AutosaveNoteRequest(contentSaved, NoteSaveScope.Metadata)));
        Assert.Equal(newTitle, metadataSaved.Title);

        var fetched = (await alice.GetNoteAsync(note.Id)).Note;
        Assert.Equal(newTitle, fetched.Title);
        Assert.Equal("after", fetched.Body);
        Assert.Equal(["tagged"], fetched.Tags);
    }

    [Fact]
    public async Task Put_with_a_body_note_id_that_differs_from_the_route_is_400()
    {
        var alice = await AliceAsync();
        var note = await alice.CreateNoteAsync(Unique("mismatch-"));

        var response = await alice.SendJsonAsync(
            HttpMethod.Put, $"/api/notes/{Guid.NewGuid()}", new AutosaveNoteRequest(note, NoteSaveScope.Metadata));

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Validation, response);
    }

    [Fact]
    public async Task List_is_newest_first_and_filters_by_text()
    {
        var alice = await AliceAsync();
        var token = Unique("order");
        var first = await alice.CreateNoteAsync($"{token} first");
        await Task.Delay(20);
        var second = await alice.CreateNoteAsync($"{token} second");

        var list = await ListAsync(alice, $"?q={token}");

        Assert.Equal([second.Id, first.Id], list.Select(n => n.Id));
        Assert.Single(await ListAsync(alice, $"?q={token}&limit=1"));
    }

    [Fact]
    public async Task List_with_limit_zero_is_400()
    {
        var alice = await AliceAsync();

        var response = await alice.GetAsync("/api/notes?limit=0");

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.Validation, response);
    }

    [Fact]
    public async Task SharedWithMe_scope_lists_only_notes_shared_with_the_caller()
    {
        var alice = await AliceAsync();
        var bob = await BobAsync();
        var token = Unique("scope");
        var shared = await alice.CreateNoteAsync($"{token} shared");
        await alice.CreateNoteAsync($"{token} private");
        await alice.ShareAsync(shared.Id, app.Bob, NoteSharePermission.Read);

        var all = await ListAsync(bob, $"?q={token}");
        var sharedOnly = await ListAsync(bob, $"?q={token}&scope=SharedWithMe");
        var aliceSharedScope = await ListAsync(alice, $"?q={token}&scope=SharedWithMe");

        Assert.Equal([shared.Id], all.Select(n => n.Id));
        var row = Assert.Single(sharedOnly);
        Assert.Equal(NoteSharePermission.Read, row.SharedWithMe!.Permission);
        Assert.Equal(app.Alice.Id, row.OwnerUserId);
        Assert.Empty(aliceSharedScope);
    }

    [Fact]
    public async Task Tag_endpoints_return_the_callers_tags()
    {
        var alice = await AliceAsync();
        var tag = Unique("zztag");
        await alice.CreateNoteAsync(Unique("tags-"), "", tag);

        var suggestions = await ApiTestClient.ReadAsync<string[]>(await alice.GetAsync($"/api/notes/tag-suggestions?term={tag[..8]}&limit=5"));
        var all = await ApiTestClient.ReadAsync<string[]>(await alice.GetAsync("/api/notes/tags"));

        Assert.Contains(tag, suggestions);
        Assert.Contains(tag, all);
    }

    [Fact]
    public async Task Trash_restore_and_purge_round_trip()
    {
        var alice = await AliceAsync();
        var note = await alice.CreateNoteAsync(Unique("trash-"), "keep me");

        Assert.Equal(HttpStatusCode.NoContent, (await alice.SendAsync(HttpMethod.Delete, $"/api/notes/{note.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync($"/api/notes/{note.Id}")).StatusCode);
        var trashed = await ApiTestClient.ReadAsync<IReadOnlyList<TrashedNoteSummary>>(await alice.GetAsync("/api/trash"));
        Assert.Contains(trashed, t => t.Id == note.Id);

        var restored = await ApiTestClient.ReadAsync<Note>(await alice.SendAsync(HttpMethod.Post, $"/api/trash/{note.Id}/restore"));
        Assert.Equal("keep me", restored.Body);
        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync($"/api/notes/{note.Id}")).StatusCode);

        await alice.SendAsync(HttpMethod.Delete, $"/api/notes/{note.Id}");
        Assert.Equal(HttpStatusCode.NoContent, (await alice.SendAsync(HttpMethod.Delete, $"/api/trash/{note.Id}")).StatusCode);
        trashed = await ApiTestClient.ReadAsync<IReadOnlyList<TrashedNoteSummary>>(await alice.GetAsync("/api/trash"));
        Assert.DoesNotContain(trashed, t => t.Id == note.Id);
    }

    [Fact]
    public async Task Restoring_a_note_that_is_not_in_the_trash_is_404()
    {
        var alice = await AliceAsync();

        var response = await alice.SendAsync(HttpMethod.Post, $"/api/trash/{Guid.NewGuid()}/restore");

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.NotFound, ApiErrorCodes.NoteNotFound, response);
    }

    [Fact]
    public async Task Another_users_note_is_404_to_get_and_put_and_delete_is_a_no_op()
    {
        var alice = await AliceAsync();
        var bob = await BobAsync();
        var note = await alice.CreateNoteAsync(Unique("private-"), "secret");

        var get = await bob.GetAsync($"/api/notes/{note.Id}");
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.NotFound, ApiErrorCodes.NoteNotFound, get);

        note.Body = "overwritten";
        var put = await bob.SendJsonAsync(HttpMethod.Put, $"/api/notes/{note.Id}", new AutosaveNoteRequest(note, NoteSaveScope.ContentOnly));
        await ApiTestClient.AssertProblemAsync(HttpStatusCode.NotFound, ApiErrorCodes.NoteNotFound, put);

        var delete = await bob.SendAsync(HttpMethod.Delete, $"/api/notes/{note.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var stillThere = await alice.GetNoteAsync(note.Id);
        Assert.Equal("secret", stillThere.Note.Body);
        Assert.True(File.Exists(Path.Combine(app.NotesPath, app.Alice.Id.ToString(), $"{note.Id}.md")));
    }
}
