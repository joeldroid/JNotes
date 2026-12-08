using System.Net;
using JNotes.ApiTests.Infrastructure;
using JNotes.Client.Api;
using JNotes.Client.Auth;
using JNotes.Contracts.Api;
using JNotes.Core.Data;
using JNotes.Core.Users;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.ApiTests;

/// <summary>
/// The browser client's <c>Http*</c> services, run over the in-process server: the same calls the WASM pages will make,
/// checking that the Contracts interfaces behave like Core's (typed exceptions) and that session loss / a stale antiforgery
/// token are handled.
/// </summary>
[Collection(ApiCollection.Name)]
public class ClientContractTests(ApiAppFixture app)
{
    private sealed class RecordingUnauthorizedHandler : IUnauthorizedHandler
    {
        public int Calls { get; private set; }

        public void OnUnauthorized() => Calls++;
    }

    /// <summary>Corrupts the antiforgery header of the first non-GET request it sees, once.</summary>
    private sealed class StaleTokenHandler : DelegatingHandler
    {
        public bool Armed { get; set; }

        public int Corrupted { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Armed && request.Method != HttpMethod.Get && request.Headers.Contains(ApiHeaders.Antiforgery))
            {
                request.Headers.Remove(ApiHeaders.Antiforgery);
                request.Headers.TryAddWithoutValidation(ApiHeaders.Antiforgery, "stale-token");
                Armed = false;
                Corrupted++;
            }

            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed record Client(
        HttpNoteService Notes,
        HttpNoteSharingService Sharing,
        HttpAccountService Account,
        HttpImageUploadService Images,
        RecordingUnauthorizedHandler Unauthorized,
        HttpClient Http,
        ClientSession Session);

    private async Task<Client> ClientForAsync(ApiUser user, params DelegatingHandler[] handlers)
    {
        // Sign in through the real form, then build the browser services over the very same cookie-carrying HttpClient.
        return await ClientForAsync(await ApiTestClient.SignInAsync(app, user, handlers));
    }

    private static async Task<Client> ClientForAsync(ApiTestClient signedIn)
    {
        var session = new ClientSession(signedIn.Http);
        await session.LoadAsync();
        var unauthorized = new RecordingUnauthorizedHandler();
        var api = new JNotesApiClient(signedIn.Http, session, unauthorized);
        return new Client(new HttpNoteService(api), new HttpNoteSharingService(api), new HttpAccountService(api), new HttpImageUploadService(api), unauthorized, signedIn.Http, session);
    }

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..10];

    [Fact]
    public async Task Notes_round_trip_through_the_http_services()
    {
        var alice = await ClientForAsync(app.Alice);

        var created = await alice.Notes.CreateAsync(Unique("client-"), ["a", "b"], "body");
        created.Body = "edited";
        var saved = await alice.Notes.AutosaveAsync(created, NoteSaveScope.ContentOnly);
        var fetched = await alice.Notes.GetWithAccessAsync(created.Id);
        var listed = await alice.Notes.ListAsync(new NoteSearchQuery(created.Title));

        Assert.Equal("edited", saved.Body);
        Assert.Equal("edited", fetched.Note.Body);
        Assert.True(fetched.Access.IsOwner);
        Assert.Contains(listed, n => n.Id == created.Id);

        await alice.Notes.TrashAsync(created.Id);
        Assert.Contains(await alice.Notes.ListTrashAsync(), t => t.Id == created.Id);
        await alice.Notes.RestoreAsync(created.Id);
        await alice.Notes.TrashAsync(created.Id);
        await alice.Notes.PurgeAsync(created.Id);
        Assert.DoesNotContain(await alice.Notes.ListTrashAsync(), t => t.Id == created.Id);
    }

    [Fact]
    public async Task The_http_list_carries_the_Own_scope_and_the_offset()
    {
        var aliceUser = await app.CreateThrowawayUserAsync();
        var alice = await ClientForAsync(aliceUser);
        var bob = await ClientForAsync(await app.CreateThrowawayUserAsync());
        var token = Unique("scope-");
        var shared = await bob.Notes.CreateAsync($"{token} bob", [], "x");
        await bob.Sharing.ShareAsync(shared.Id, aliceUser.Id, NoteSharePermission.Read);
        var ownIds = new List<Guid>();
        foreach (var n in Enumerable.Range(0, 3))
        {
            await Task.Delay(20);
            ownIds.Add((await alice.Notes.CreateAsync($"{token} alice {n}", [], "x")).Id);
        }

        var all = await alice.Notes.ListAsync(new NoteSearchQuery(token));
        var own = await alice.Notes.ListAsync(new NoteSearchQuery(token, Scope: NoteListScope.Own));
        var page = await alice.Notes.ListAsync(new NoteSearchQuery(token, Scope: NoteListScope.Own, Limit: 2, Offset: 1));

        Assert.Contains(all, n => n.Id == shared.Id);
        Assert.Equal(Enumerable.Reverse(ownIds), own.Select(n => n.Id));
        Assert.Equal(own.Skip(1).Take(2).Select(n => n.Id), page.Select(n => n.Id));
        Assert.Equal("api/notes?q=" + token + "&scope=Own&limit=2&offset=1", ApiRoutes.NoteList(new NoteSearchQuery(token, Scope: NoteListScope.Own, Limit: 2, Offset: 1)));
        await Assert.ThrowsAsync<ApiException>(() => alice.Notes.ListAsync(new NoteSearchQuery(Offset: -1)));
    }

    [Fact]
    public async Task A_missing_or_foreign_note_throws_NoteNotFoundException_with_its_id()
    {
        var bob = await ClientForAsync(app.Bob);
        var id = Guid.NewGuid();

        var ex = await Assert.ThrowsAsync<NoteNotFoundException>(() => bob.Notes.GetWithAccessAsync(id));

        Assert.Equal(id, ex.NoteId);
    }

    [Fact]
    public async Task A_Read_recipients_save_throws_NoteAccessDeniedException()
    {
        var alice = await ClientForAsync(app.Alice);
        var bob = await ClientForAsync(app.Bob);
        var note = await alice.Notes.CreateAsync(Unique("denied-"), [], "x");
        await alice.Sharing.ShareAsync(note.Id, app.Bob.Id, NoteSharePermission.Read);

        var shared = await bob.Notes.GetAsync(note.Id);
        shared.Body = "y";

        var ex = await Assert.ThrowsAsync<NoteAccessDeniedException>(() => bob.Notes.AutosaveAsync(shared, NoteSaveScope.ContentOnly));
        Assert.Equal(note.Id, ex.NoteId);
        await Assert.ThrowsAsync<NoteAccessDeniedException>(() => bob.Sharing.ListSharesAsync(note.Id));
    }

    [Fact]
    public async Task Sharing_with_yourself_throws_InvalidOperationException()
    {
        var alice = await ClientForAsync(app.Alice);
        var note = await alice.Notes.CreateAsync(Unique("self-"), [], "");

        await Assert.ThrowsAsync<InvalidOperationException>(() => alice.Sharing.ShareAsync(note.Id, app.Alice.Id, NoteSharePermission.Edit));
    }

    [Fact]
    public async Task Sharing_lists_entries_candidates_and_supports_leave()
    {
        var alice = await ClientForAsync(app.Alice);
        var bob = await ClientForAsync(app.Bob);
        var note = await alice.Notes.CreateAsync(Unique("share-"), [], "");

        Assert.Contains(await alice.Sharing.SearchRecipientsAsync(note.Id, "bo"), c => c.UserId == app.Bob.Id);
        await alice.Sharing.ShareAsync(note.Id, app.Bob.Id, NoteSharePermission.Edit);
        var entry = Assert.Single(await alice.Sharing.ListSharesAsync(note.Id));
        Assert.Equal(NoteSharePermission.Edit, entry.Permission);

        await bob.Sharing.LeaveAsync(note.Id);
        await Assert.ThrowsAsync<NoteNotFoundException>(() => bob.Notes.GetAsync(note.Id));
        Assert.Empty(await alice.Sharing.ListSharesAsync(note.Id));
    }

    [Fact]
    public async Task Image_uploads_return_a_stored_name_and_map_refusals_to_the_typed_exceptions()
    {
        var alice = await ClientForAsync(app.Alice);
        var png = new byte[64];
        byte[] header = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        header.CopyTo(png, 0);

        var name = await alice.Images.SaveAsync(new MemoryStream(png));
        Assert.True(ImageFormat.IsStoredFileName(name));

        await Assert.ThrowsAsync<UnsupportedImageException>(() => alice.Images.SaveAsync(new MemoryStream("plain text"u8.ToArray())));
        await Assert.ThrowsAsync<ImageTooLargeException>(() => alice.Images.SaveAsync(new MemoryStream(new byte[ImageFormat.MaxBytes + 1])));
    }

    [Fact]
    public async Task An_Edit_recipients_image_goes_through_the_note_scoped_upload()
    {
        var alice = await ClientForAsync(app.Alice);
        var bob = await ClientForAsync(app.Bob);
        var note = await alice.Notes.CreateAsync(Unique("img-"), [], "");
        await alice.Sharing.ShareAsync(note.Id, app.Bob.Id, NoteSharePermission.Edit);
        var png = new byte[64];
        byte[] header = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        header.CopyTo(png, 0);

        var name = await bob.Notes.SaveImageAsync(note.Id, new MemoryStream(png));

        Assert.True(ImageFormat.IsStoredFileName(name));
    }

    [Fact]
    public async Task Account_calls_map_to_typed_exceptions()
    {
        var taken = Guid.NewGuid().ToString("N") + "@example.com";
        await app.CreateThrowawayUserAsync(UserRole.Member, taken);
        var admin = await app.CreateThrowawayUserAsync(UserRole.Admin, Guid.NewGuid().ToString("N") + "@example.com");
        var adminClient = await ClientForAsync(admin);

        var me = await adminClient.Account.GetMyAccountAsync();
        Assert.True(me!.IsAdmin);

        var duplicate = await Assert.ThrowsAsync<DuplicateEmailException>(() => adminClient.Account.UpdateMyProfileAsync(null, null, taken));
        Assert.Equal(taken, duplicate.Email);
        await Assert.ThrowsAsync<IncorrectPasswordException>(() => adminClient.Account.ChangeMyPasswordAsync("wrong", "a-long-new-password"));
        await Assert.ThrowsAsync<PasswordPolicyException>(() => adminClient.Account.ChangeMyPasswordAsync(admin.Password, "short"));

        var member = await app.CreateThrowawayUserAsync(UserRole.Member, Guid.NewGuid().ToString("N") + "@example.com");
        var memberClient = await ClientForAsync(member);
        await Assert.ThrowsAsync<InvalidOperationException>(() => memberClient.Account.UpdateMyProfileAsync(null, null, null));
    }

    [Fact]
    public async Task A_throttled_password_change_throws_TooManyAttemptsException_with_the_servers_message()
    {
        var client = await ClientForAsync(await app.CreateThrowawayUserAsync());
        for (var i = 0; i < 10; i++)
        {
            await Assert.ThrowsAsync<IncorrectPasswordException>(() => client.Account.ChangeMyPasswordAsync("wrong", "a-long-new-password"));
        }

        var ex = await Assert.ThrowsAsync<TooManyAttemptsException>(() => client.Account.ChangeMyPasswordAsync("wrong", "a-long-new-password"));

        Assert.Equal("Too many failed sign-in attempts. Try again in 15 minutes.", ex.Message);
        Assert.Equal(0, client.Unauthorized.Calls);
    }

    [Fact]
    public async Task Setting_a_first_password_without_a_recent_sign_in_throws_ReauthenticationRequiredException()
    {
        var user = await app.CreateOidcOnlyUserAsync();
        var (name, value) = await Tests.Infrastructure.TestAuthCookie.ForUserAsync(app.Services, user.Id, DateTimeOffset.UtcNow.AddHours(-1));
        var client = await ClientForAsync(await ApiTestClient.FromCookieAsync(app, user, name, value));

        var me = await client.Account.GetMyAccountAsync();
        Assert.True(me!.MustReauthenticateToSetPassword);
        await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => client.Account.ChangeMyPasswordAsync(null, "a-long-new-password"));
    }

    [Fact]
    public async Task A_401_invokes_the_unauthorized_handler_and_throws_ApiException()
    {
        var doomed = await app.CreateThrowawayUserAsync();
        var client = await ClientForAsync(doomed);
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserManagementService>().DeleteUserAsync(doomed.Id, app.Admin.Id);
        }

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.Notes.ListAsync(new NoteSearchQuery()));

        Assert.Equal(401, ex.Status);
        Assert.Equal(1, client.Unauthorized.Calls);
    }

    [Fact]
    public async Task An_antiforgery_retry_is_not_resent_after_another_user_signed_in_in_the_same_browser()
    {
        var alice = await ClientForAsync(app.Alice);

        // Same cookie jar: the browser's cookie is now bob's while the client still holds alice's token.
        await ApiTestClient.LoginAsync(alice.Http, app.Bob.Username, app.Bob.Password);

        var title = Unique("switched-");
        var first = await Assert.ThrowsAsync<ApiException>(() => alice.Notes.CreateAsync(title, [], "x"));
        Assert.True(first.IsUnauthorized);
        Assert.Equal(1, alice.Unauthorized.Calls);

        // The user cancelled the redirect: later writes still go out with the old token and keep failing.
        var second = await Assert.ThrowsAsync<ApiException>(() => alice.Notes.CreateAsync(title, [], "x"));
        Assert.True(second.IsUnauthorized);
        Assert.Equal(2, alice.Unauthorized.Calls);

        Assert.Equal(app.Alice.Id, alice.Session.Current.UserId);

        var bob = await ApiTestClient.SignInAsync(app, app.Bob);
        Assert.Empty(await ApiTestClient.ReadAsync<IReadOnlyList<NoteSummary>>(await bob.GetAsync($"/api/notes?q={title}")));
    }

    [Fact]
    public async Task A_stale_antiforgery_token_is_refreshed_and_the_call_retried_once()
    {
        var stale = new StaleTokenHandler();
        var alice = await ClientForAsync(app.Alice, stale);

        stale.Armed = true;
        var note = await alice.Notes.CreateAsync(Unique("retry-"), [], "survived");

        Assert.Equal(1, stale.Corrupted);
        Assert.Equal("survived", (await alice.Notes.GetAsync(note.Id)).Body);
        Assert.Equal(0, alice.Unauthorized.Calls);
    }

    [Fact]
    public async Task An_upload_is_resent_on_the_antiforgery_retry()
    {
        var stale = new StaleTokenHandler();
        var alice = await ClientForAsync(app.Alice, stale);
        var png = new byte[64];
        byte[] header = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        header.CopyTo(png, 0);

        stale.Armed = true;
        var name = await alice.Images.SaveAsync(new MemoryStream(png));

        Assert.Equal(1, stale.Corrupted);
        Assert.True(ImageFormat.IsStoredFileName(name));
    }

    [Fact]
    public async Task A_token_that_stays_stale_is_retried_only_once_then_surfaces_as_ApiException()
    {
        // An antiforgery header that stays wrong even after the refresh must not loop: one retry, then an ApiException.
        var alwaysStale = new AlwaysStaleHandler();
        var alice = await ClientForAsync(app.Alice, alwaysStale);

        alwaysStale.Armed = true;
        var ex = await Assert.ThrowsAsync<ApiException>(() => alice.Notes.CreateAsync(Unique("loop-"), [], ""));

        Assert.Equal((int)HttpStatusCode.BadRequest, ex.Status);
        Assert.Equal(ApiErrorCodes.Antiforgery, ex.Code);
    }

    private sealed class AlwaysStaleHandler : DelegatingHandler
    {
        public bool Armed { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Armed && request.Method != HttpMethod.Get)
            {
                request.Headers.Remove(ApiHeaders.Antiforgery);
                request.Headers.TryAddWithoutValidation(ApiHeaders.Antiforgery, "never-valid");
            }

            return base.SendAsync(request, cancellationToken);
        }
    }

    [Fact]
    public async Task SetMyThemeAsync_round_trips_through_the_http_account_service()
    {
        var client = await ClientForAsync(await app.CreateThrowawayUserAsync());

        await client.Account.SetMyThemeAsync(ThemePreference.Light);

        Assert.Equal(ThemePreference.Light, (await client.Account.GetMyAccountAsync())!.Theme);
    }
}
