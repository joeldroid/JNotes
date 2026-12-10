using System.Text.RegularExpressions;
using JNotes.Core.Data;
using JNotes.Core.Users;
using JNotes.UiTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>Administration in the browser: no reload on the way in or out, user management over <c>/api/admin</c>, and no way in for a Member.</summary>
[Collection(UiCollection.Name)]
public sealed class AdministrationTests(UiAppFixture app, ITestOutputHelper output)
{
    private static readonly ViewportSize Wide = new() { Width = 1280, Height = 800 };

    [UiFact]
    public async Task Switching_between_a_note_tab_and_Administration_does_not_reload_the_page()
    {
        var title = Ui.Unique("No reload");
        var id = await app.SeedNoteAsync(app.Admin, title, "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            var documents = 0;
            var sockets = new List<string>();
            s.Page.Request += (_, request) =>
            {
                if (request.ResourceType == "document")
                {
                    Interlocked.Increment(ref documents);
                }
            };
            s.Page.WebSocket += (_, socket) => sockets.Add(socket.Url);
            var noteHeading = s.Page.GetByRole(AriaRole.Heading, new() { Name = title, Level = 1 });

            await s.GotoInteractiveAsync($"/notes/{id}");
            await Expect(noteHeading).ToBeVisibleAsync();
            var mark = await Ui.MarkDocumentAsync(s.Page);
            var documentsAtMark = Volatile.Read(ref documents);

            await OpenAdministrationAsync(s.Page);
            await Expect(Ui.TabLabels(s.Page)).ToHaveTextAsync(["Administration", title]);

            await Ui.Tab(s.Page, title).ClickAsync();
            await Expect(noteHeading).ToBeVisibleAsync();
            await Ui.Tab(s.Page, "Administration").ClickAsync();
            await Expect(AdministrationHeading(s.Page)).ToBeVisibleAsync();

            // Closing the note tab while it is shown lands on its neighbour, the page tab.
            await Ui.Tab(s.Page, title).ClickAsync();
            await Expect(noteHeading).ToBeVisibleAsync();
            await Ui.Tabs(s.Page).GetByRole(AriaRole.Button, new() { Name = $"Close {title}", Exact = true }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/settings$"));
            await Expect(AdministrationHeading(s.Page)).ToBeVisibleAsync();

            await Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = "All notes" }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("^[^?#]*/$"));
            await OpenAdministrationAsync(s.Page);

            await Ui.ExpectSameDocumentAsync(s.Page, mark);
            Assert.Equal(documentsAtMark, Volatile.Read(ref documents));
            Assert.DoesNotContain(sockets, url => url.Contains("/_blazor", StringComparison.Ordinal));
        }, s);
    }

    [UiFact]
    public async Task Administration_manages_users_end_to_end()
    {
        var username = "dora" + Ui.Token();
        var password = "pw-" + Guid.NewGuid().ToString("N");
        var newPassword = "pw-" + Guid.NewGuid().ToString("N");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await using var fresh = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/settings");
            var mark = await Ui.MarkDocumentAsync(s.Page);
            var row = UserRow(s.Page, username);

            async Task AddAsync()
            {
                await s.Page.Locator("#new-username").FillAsync(username);
                await s.Page.Locator("#new-user-password").FillAsync(password);
                await s.Page.GetByRole(AriaRole.Button, new() { Name = "Add user" }).ClickAsync();
            }

            await AddAsync();
            await Expect(row).ToHaveCountAsync(1);
            await Expect(row.GetByRole(AriaRole.Cell, new() { Name = "Member", Exact = true })).ToBeVisibleAsync();
            await Expect(s.Page.Locator("#new-username")).ToHaveValueAsync("");

            s.Allow(@"http 409: POST .*/api/admin/users");
            s.Allow(@"console\.error: Failed to load resource: the server responded with a status of 409");
            await AddAsync();
            await Expect(s.Page.GetByText($"Username '{username}' is already taken.")).ToBeVisibleAsync();

            await row.GetByRole(AriaRole.Button, new() { Name = "Edit profile" }).ClickAsync();
            await s.Page.Locator("#edit-first-name").FillAsync("Dora");
            await Ui.ConfirmDialogAsync(s.Page, "Save");
            await Expect(s.Page.Locator("dialog[open]")).ToHaveCountAsync(0);
            await Expect(row.GetByRole(AriaRole.Cell, new() { Name = "Dora", Exact = true })).ToBeVisibleAsync();

            await row.GetByRole(AriaRole.Button, new() { Name = "Reset password" }).ClickAsync();
            await s.Page.Locator("#reset-password").FillAsync(newPassword);
            await Ui.ConfirmDialogAsync(s.Page, "Set password");
            await Expect(s.Page.Locator("dialog[open]")).ToHaveCountAsync(0);
            await SignInAsync(fresh.Page, username, newPassword);

            await row.GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
            await Ui.ConfirmDialogAsync(s.Page, "Delete");
            await Expect(row).ToHaveCountAsync(0);

            await Ui.ExpectSameDocumentAsync(s.Page, mark);
        }, s, fresh);
    }

    [UiFact]
    public async Task A_failed_action_shows_its_error_beside_the_control()
    {
        var username = "fail" + Ui.Token();
        Guid userId;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            userId = (await users.CreateUserAsync(username, UserRole.Member, null, "pw-" + Guid.NewGuid().ToString("N"))).Id;
        }

        // A file where their archived folder would go makes the delete fail for real.
        Directory.CreateDirectory(Path.Combine(app.NotesPath, userId.ToString()));
        Directory.CreateDirectory(Path.Combine(app.NotesPath, "deleted"));
        await File.WriteAllTextAsync(Path.Combine(app.NotesPath, "deleted", userId.ToString()), "in the way");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/settings");
            var row = UserRow(s.Page, username);
            var dialog = s.Page.Locator("dialog[open]");

            s.Allow(@"http 500: DELETE .*/api/admin/users/.*");
            s.Allow(@"console\.error: Failed to load resource: the server responded with a status of 500.*");
            await row.GetByRole(AriaRole.Button, new() { Name = "Delete" }).ClickAsync();
            await Ui.ConfirmDialogAsync(s.Page, "Delete");
            await Expect(dialog.GetByText("Couldn't delete the user. See the server log.")).ToBeVisibleAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
            await Expect(row).ToHaveCountAsync(1);

            // No server at all: the failure a handler can't name in advance.
            s.Allow(@"requestfailed POST .*/api/admin/index/rescan .*");
            s.Allow(@"console\.error: Failed to load resource: net::ERR_INTERNET_DISCONNECTED");
            await s.Context.SetOfflineAsync(true);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Rescan now" }).ClickAsync();
            await Expect(s.Page.GetByText("Couldn't rescan the notes folder.")).ToBeVisibleAsync();
            await Expect(s.Page.GetByRole(AriaRole.Button, new() { Name = "Rescan now" })).ToBeEnabledAsync();
            await s.Context.SetOfflineAsync(false);
        }, s);
    }

    [UiFact]
    public async Task Editing_your_own_row_updates_the_account_widget_without_a_reload()
    {
        var username = "own" + Ui.Token();
        var password = "pw-" + Guid.NewGuid().ToString("N");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserRepository>().CreateUserAsync(username, UserRole.Admin, null, password);
        }

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await SignInAsync(s.Page, username, password);
            await s.GotoInteractiveAsync("/settings");
            await Expect(Ui.AccountToggle(s.Page)).ToHaveAttributeAsync("title", username);
            var mark = await Ui.MarkDocumentAsync(s.Page);

            await UserRow(s.Page, $"{username} (you)").GetByRole(AriaRole.Button, new() { Name = "Edit profile" }).ClickAsync();
            await s.Page.Locator("#edit-first-name").FillAsync("Ada");
            await Ui.ConfirmDialogAsync(s.Page, "Save");

            await Expect(Ui.AccountToggle(s.Page)).ToHaveAttributeAsync("title", "Ada");
            await Ui.ExpectSameDocumentAsync(s.Page, mark);
        }, s);
    }

    [UiFact]
    public async Task A_member_is_refused_Administration_in_the_app_too()
    {
        await using var s = await UiSession.StartAsync(app, app.Bob, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            var adminRequests = new List<string>();
            s.Page.Request += (_, request) =>
            {
                if (request.Url.Contains("/api/admin", StringComparison.Ordinal))
                {
                    adminRequests.Add(request.Url);
                }
            };

            await s.GotoInteractiveAsync("/");
            await s.Page.EvaluateAsync("() => Blazor.navigateTo('/settings')");

            await Expect(s.Page.Locator("main.jn-page").GetByText("You are not authorized to view this page.")).ToBeVisibleAsync();
            await Expect(AdministrationHeading(s.Page)).ToHaveCountAsync(0);
            await s.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            Assert.Empty(adminRequests);
        }, s);
    }

    private static ILocator AdministrationHeading(IPage page) =>
        page.GetByRole(AriaRole.Heading, new() { Name = "Administration", Level = 1 });

    private static async Task OpenAdministrationAsync(IPage page)
    {
        await Ui.AccountToggle(page).ClickAsync();
        await page.GetByRole(AriaRole.Menuitem, new() { Name = "Administration", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(new Regex("/settings$"));
        await Expect(AdministrationHeading(page)).ToBeVisibleAsync();
    }

    private static ILocator UserRow(IPage page, string usernameCell) =>
        page.GetByRole(AriaRole.Row).Filter(new() { Has = page.GetByRole(AriaRole.Cell, new() { Name = usernameCell, Exact = true }) });

    private static async Task SignInAsync(IPage page, string username, string password)
    {
        await page.GotoAsync("/login");
        await page.GetByLabel("Username").FillAsync(username);
        await page.GetByLabel("Password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await page.WaitForURLAsync(new Regex("^[^?#]*/$"));
        await Expect(Ui.NewNoteButton(page)).ToBeVisibleAsync();
    }
}
