using System.Text.RegularExpressions;
using JNotes.Core.Data;
using JNotes.Core.Users;
using JNotes.UiTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>
/// A signed-in user is deleted while their tab is open: the next in-app navigation makes an <c>/api</c> request that
/// answers 401, which sends the browser to <c>/login</c> with a full page load. The pages must swallow that 401 quietly
/// (no <c>crit</c> console entry, no error banner), so the session's strict console check stays on. Only the 401 request
/// lines themselves are allowed. Each test uses its own throwaway Member, because the deleted account can't sign in again.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class SessionLossTests(UiAppFixture app, ITestOutputHelper output)
{
    [UiFact]
    public async Task Searching_after_the_account_is_deleted_goes_to_a_plain_login()
    {
        var user = await CreateUserAsync();
        await using var s = await StartSignedInAsync(user);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            AllowSessionLoss(s);
            await DeleteUserAsync(user);

            var search = s.Page.GetByPlaceholder("Search", new() { Exact = true });
            await search.ClickAsync();
            await search.FillAsync("zz");
            await search.PressAsync("Enter");

            await ExpectPlainLoginAsync(s.Page);
        }, s);
    }

    [UiFact]
    public async Task All_Notes_after_the_account_is_deleted_goes_to_a_plain_login()
    {
        var user = await CreateUserAsync();
        await using var s = await StartSignedInAsync(user);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/trash");
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Trash", Level = 1 })).ToBeVisibleAsync();
            AllowSessionLoss(s);
            await DeleteUserAsync(user);

            await s.Page.GetByRole(AriaRole.Link, new() { Name = "All Notes" }).ClickAsync();

            await ExpectPlainLoginAsync(s.Page);
        }, s);
    }

    [UiFact]
    public async Task Opening_the_editor_after_the_account_is_deleted_goes_to_login_returning_to_the_editor()
    {
        var user = await CreateUserAsync();
        var title = Ui.Unique("Session loss");
        var id = await app.SeedNoteAsync(user, title, "body");
        await using var s = await StartSignedInAsync(user);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}");
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = title, Level = 1 })).ToBeVisibleAsync();
            AllowSessionLoss(s);
            await DeleteUserAsync(user);

            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Edit" }).ClickAsync();

            // A polling assertion rather than WaitForURL: the sidebar's and the page's 401s each start a full load, and
            // WaitForURL fails when the second aborts the first.
            await Expect(s.Page).ToHaveURLAsync(new Regex($"/login\\?returnUrl=%2Fnotes%2F{id}%2Fedit$"));
            await Expect(s.Page.GetByRole(AriaRole.Button, new() { Name = "Sign in" })).ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task Saving_a_draft_after_the_account_is_deleted_goes_to_login_without_the_discard_dialog()
    {
        var user = await CreateUserAsync();
        var title = Ui.Unique("Draft session loss");
        await using var s = await StartSignedInAsync(user);
        await UiSession.RunAsync(async () =>
        {
            // The draft has content, so the browser's "Leave site?" prompt also guards the redirect; accept it like a user would.
            s.Page.Dialog += async (_, dialog) => await dialog.AcceptAsync();

            await s.GotoInteractiveAsync("/notes/new");
            await s.Page.GetByLabel("Title").FillAsync(title);
            AllowSessionLoss(s);
            s.Allow(@"http 401: POST .*/api/notes");
            await DeleteUserAsync(user);

            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();

            // Not stalled by the editor's own "Discard this new note?" dialog.
            await Expect(s.Page).ToHaveURLAsync(new Regex("/login\\?returnUrl=%2Fnotes%2Fnew$"));
            await Expect(s.Page.GetByRole(AriaRole.Button, new() { Name = "Sign in" })).ToBeVisibleAsync();
        }, s);
    }

    // Only the deliberate 401 request lines; any other problem (notably a console "crit") still fails the test.
    private static void AllowSessionLoss(UiSession s)
    {
        s.Allow(@"http 401: GET .*/api/");
        s.Allow(@"console\.error: Failed to load resource: the server responded with a status of 401");
    }

    private static async Task ExpectPlainLoginAsync(IPage page)
    {
        // No query string at all: the root path never carries a returnUrl. Polling, not WaitForURL (see above).
        await Expect(page).ToHaveURLAsync(new Regex("^https?://[^/?#]+/login$"));
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sign in" })).ToBeVisibleAsync();
    }

    private async Task<UiSession> StartSignedInAsync(UiUser user)
    {
        var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await s.Page.GotoAsync("/login");
        await s.Page.GetByLabel("Username").FillAsync(user.Username);
        await s.Page.GetByLabel("Password").FillAsync(user.Password);
        await s.Page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await s.Page.WaitForURLAsync(url => !url.Contains("/login", StringComparison.Ordinal));
        await Expect(s.Page.GetByRole(AriaRole.Link, new() { Name = "New Note" })).ToBeVisibleAsync();
        return s;
    }

    private async Task<UiUser> CreateUserAsync()
    {
        var username = "dave" + Ui.Token();
        var password = "pw-" + Guid.NewGuid().ToString("N");
        await using var scope = app.Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<IUserRepository>().CreateUserAsync(username, UserRole.Member, null, password);
        return new UiUser(account.Id, username, password, StorageState: null);
    }

    private async Task DeleteUserAsync(UiUser user)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IUserManagementService>().DeleteUserAsync(user.Id, app.Admin.Id);
    }
}
