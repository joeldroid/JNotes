using System.Net;
using JNotes.ApiTests.Infrastructure;
using JNotes.Contracts.Api;

namespace JNotes.ApiTests;

[Collection(ApiCollection.Name)]
public class SharingApiTests(ApiAppFixture app)
{
    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..10];

    [Fact]
    public async Task A_Read_recipient_can_view_but_not_save()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var bob = await ApiTestClient.SignInAsync(app, app.Bob);
        var note = await alice.CreateNoteAsync(Unique("read-"), "original");
        await alice.ShareAsync(note.Id, app.Bob, NoteSharePermission.Read);

        var view = await bob.GetNoteAsync(note.Id);
        Assert.Equal(NoteAccessLevel.Read, view.Access.Level);
        Assert.False(view.Access.CanEditBody);

        view.Note.Body = "tampered";
        var put = await bob.SendJsonAsync(HttpMethod.Put, $"/api/notes/{note.Id}", new AutosaveNoteRequest(view.Note, NoteSaveScope.ContentOnly));

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.Forbidden, ApiErrorCodes.NoteAccessDenied, put);
        Assert.Equal("original", (await alice.GetNoteAsync(note.Id)).Note.Body);
    }

    [Fact]
    public async Task An_Edit_recipient_changes_only_the_body()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var bob = await ApiTestClient.SignInAsync(app, app.Bob);
        var title = Unique("edit-");
        var note = await alice.CreateNoteAsync(title, "original", "keep");
        await alice.ShareAsync(note.Id, app.Bob, NoteSharePermission.Edit);

        var view = await bob.GetNoteAsync(note.Id);
        Assert.True(view.Access.CanEditBody);
        view.Note.Title = "bob renamed it";
        view.Note.Tags = ["bobs-tag"];
        view.Note.Body = "bob's body";
        var saved = await ApiTestClient.ReadAsync<Note>(
            await bob.SendJsonAsync(HttpMethod.Put, $"/api/notes/{note.Id}", new AutosaveNoteRequest(view.Note, NoteSaveScope.Metadata)));

        Assert.Equal(title, saved.Title);
        Assert.Equal(["keep"], saved.Tags);
        var ownersView = (await alice.GetNoteAsync(note.Id)).Note;
        Assert.Equal(title, ownersView.Title);
        Assert.Equal(["keep"], ownersView.Tags);
        Assert.Equal("bob's body", ownersView.Body);
    }

    [Fact]
    public async Task Managing_shares_is_owner_only_and_a_stranger_sees_a_404()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var bob = await ApiTestClient.SignInAsync(app, app.Bob);
        var stranger = await ApiTestClient.SignInAsync(app, app.Admin);
        var note = await alice.CreateNoteAsync(Unique("manage-"));
        await alice.ShareAsync(note.Id, app.Bob, NoteSharePermission.Read);

        var owners = await ApiTestClient.ReadAsync<IReadOnlyList<NoteShareEntry>>(await alice.GetAsync($"/api/notes/{note.Id}/shares"));
        Assert.Equal([app.Bob.Id], owners.Select(s => s.UserId));

        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.Forbidden, ApiErrorCodes.NoteAccessDenied, await bob.GetAsync($"/api/notes/{note.Id}/shares"));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.NotFound, ApiErrorCodes.NoteNotFound, await stranger.GetAsync($"/api/notes/{note.Id}/shares"));
        await ApiTestClient.AssertProblemAsync(
            HttpStatusCode.Forbidden,
            ApiErrorCodes.NoteAccessDenied,
            await bob.SendJsonAsync(HttpMethod.Put, $"/api/notes/{note.Id}/shares/{app.Admin.Id}", new SetShareRequest(NoteSharePermission.Read)));
    }

    [Fact]
    public async Task Sharing_with_yourself_is_400_invalid_operation()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var note = await alice.CreateNoteAsync(Unique("self-"));

        var response = await alice.SendJsonAsync(
            HttpMethod.Put, $"/api/notes/{note.Id}/shares/{app.Alice.Id}", new SetShareRequest(NoteSharePermission.Read));

        await ApiTestClient.AssertProblemAsync(HttpStatusCode.BadRequest, ApiErrorCodes.InvalidOperation, response);
    }

    [Fact]
    public async Task Share_candidates_exclude_the_owner_and_never_carry_an_email()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var note = await alice.CreateNoteAsync(Unique("candidates-"));

        var response = await alice.GetAsync($"/api/notes/{note.Id}/share-candidates?term=bo&limit=5");
        var text = await response.Content.ReadAsStringAsync();
        var candidates = System.Text.Json.JsonSerializer.Deserialize(text, JNotesJsonContext.Default.IReadOnlyListShareRecipientCandidate)!;

        Assert.Contains(candidates, c => c.UserId == app.Bob.Id);
        Assert.DoesNotContain(candidates, c => c.UserId == app.Alice.Id);
        Assert.DoesNotContain("@", text);
    }

    [Fact]
    public async Task Unsharing_removes_access_and_leaving_a_share_is_204_then_404()
    {
        var alice = await ApiTestClient.SignInAsync(app, app.Alice);
        var bob = await ApiTestClient.SignInAsync(app, app.Bob);
        var left = await alice.CreateNoteAsync(Unique("leave-"));
        var removed = await alice.CreateNoteAsync(Unique("unshare-"));
        await alice.ShareAsync(left.Id, app.Bob, NoteSharePermission.Read);
        await alice.ShareAsync(removed.Id, app.Bob, NoteSharePermission.Read);

        Assert.Equal(HttpStatusCode.NoContent, (await bob.SendAsync(HttpMethod.Post, $"/api/notes/{left.Id}/leave")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/notes/{left.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await alice.SendAsync(HttpMethod.Delete, $"/api/notes/{removed.Id}/shares/{app.Bob.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/notes/{removed.Id}")).StatusCode);
    }
}
