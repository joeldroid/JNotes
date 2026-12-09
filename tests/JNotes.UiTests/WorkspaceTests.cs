using System.Text.Json;
using System.Text.RegularExpressions;
using JNotes.Core.Data;
using JNotes.Core.Users;
using JNotes.UiTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>
/// The workspace (sidebars, open folders, tabs) remembered in the browser's storage, per user. Each test's browser context
/// starts without one; tests that sign in or out use throwaway users.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class WorkspaceTests(UiAppFixture app, ITestOutputHelper output)
{
    private static readonly ViewportSize Wide = new() { Width = 1280, Height = 800 };

    [UiFact]
    public async Task A_reload_restores_sidebars_folders_and_tabs()
    {
        var tag = "t-" + Ui.Token();
        var titleA = Ui.Unique("Alpha");
        var titleB = Ui.Unique("Bravo");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        var idB = await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}/edit");
            var folder = Ui.Sidebar(s.Page).Locator("button[aria-expanded]").Filter(new() { HasText = tag });
            await folder.ClickAsync();
            await CtrlClickAsync(Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = titleB, Exact = true }));
            await Ui.Tab(s.Page, titleB).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idB}$"));
            await Expect(s.Page.Locator(".jn-right")).ToBeVisibleAsync();
            await ToggleAsync(s.Page, "Toggle right sidebar");
            await ToggleAsync(s.Page, "Toggle left sidebar");
            await Ui.ExpectRailAsync(s.Page, true);

            await s.GotoInteractiveAsync($"/notes/{idB}");

            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = titleB, Level = 1 })).ToBeVisibleAsync();
            await Ui.ExpectRailAsync(s.Page, true);
            await Expect(s.Page.Locator(".jn-right")).ToBeHiddenAsync();
            // The rail shows no folder: expanding the sidebar shows the remembered one still open.
            await ToggleAsync(s.Page, "Toggle left sidebar");
            await Ui.ExpectRailAsync(s.Page, false);
            await Expect(folder).ToHaveAttributeAsync("aria-expanded", "true");
            await Expect(Ui.Tabs(s.Page).Locator(".jn-tab-label")).ToHaveTextAsync([titleA, titleB]);
            await Ui.Tab(s.Page, titleA).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idA}/edit$"));
        }, s);
    }

    [UiFact]
    public async Task A_collapsed_sidebar_never_flashes_open()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            await ToggleAsync(s.Page, "Toggle left sidebar");
            await Ui.ExpectRailAsync(s.Page, true);
            await s.Page.AddInitScriptAsync(
                """
                window.__sawLeft = false;
                new MutationObserver(() => {
                    if (document.querySelector('.jn-shell:not(.jn-rail) .jn-sidebar')) {
                        window.__sawLeft = true;
                    }
                }).observe(document, { childList: true, subtree: true, attributes: true });
                """);

            await s.GotoInteractiveAsync("/");

            await Ui.ExpectRailAsync(s.Page, true);
            Assert.False(await s.Page.EvaluateAsync<bool>("() => window.__sawLeft"));
            // The watch does see an expanded sidebar.
            await ToggleAsync(s.Page, "Toggle left sidebar");
            await Ui.ExpectRailAsync(s.Page, false);
            Assert.True(await s.Page.EvaluateAsync<bool>("() => window.__sawLeft"));
        }, s);
    }

    [UiFact]
    public async Task A_new_note_draft_is_not_stored_and_comes_back_at_the_right_end()
    {
        var tag = "t-" + Ui.Token();
        var titleA = Ui.Unique("Alpha");
        var titleB = Ui.Unique("Bravo");
        var titleC = Ui.Unique("Charlie");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        var idB = await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);
        var idC = await app.SeedNoteAsync(app.Admin, titleC, "body of C", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            var labels = Ui.Tabs(s.Page).Locator(".jn-tab-label");
            await OpenWithBackgroundTabAsync(s, $"/notes/{idA}", tag, titleB);
            await Ui.NewNoteButton(s.Page).ClickAsync();
            await Expect(labels).ToHaveTextAsync([titleA, titleB, "New note"]);
            await CtrlClickAsync(Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = titleC, Exact = true }));
            await Expect(labels).ToHaveTextAsync([titleA, titleB, "New note", titleC]);

            await s.Page.WaitForFunctionAsync(
                "([k, id]) => (localStorage.getItem(k) ?? '').includes(id)", new object[] { Key(app.Admin), idC.ToString() });
            using (var stored = JsonDocument.Parse((await StoredAsync(s.Page, app.Admin))!))
            {
                Assert.Equal([idA, idB, idC], stored.RootElement.GetProperty("tabs").EnumerateArray().Select(tab => tab.GetProperty("noteId").GetGuid()));
                Assert.Equal(idA, stored.RootElement.GetProperty("activeNoteId").GetGuid()); // the tab the draft came from
            }

            await s.GotoInteractiveAsync("/notes/new"); // an untouched draft: no "Leave site?" prompt
            await Expect(labels).ToHaveTextAsync([titleA, titleB, titleC, "New note"]);
            await Expect(Ui.Tab(s.Page, "New note")).ToHaveAttributeAsync("aria-current", "page");

            await s.GotoInteractiveAsync("/trash");
            await Expect(labels).ToHaveTextAsync(["Trash", titleA, titleB, titleC]);
            await Expect(s.Page.Locator(".jn-tab-remembered .jn-tab-label")).ToHaveTextAsync(titleA);
        }, s);
    }

    [UiFact]
    public async Task A_tab_whose_note_is_gone_is_dropped_on_reload()
    {
        var tag = "t-" + Ui.Token();
        var titleA = Ui.Unique("Alpha");
        var titleB = Ui.Unique("Bravo");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        var idB = await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await OpenWithBackgroundTabAsync(s, $"/notes/{idA}", tag, titleB);
            await app.TrashNoteBehindTheAppAsync(app.Admin, idB);

            await s.GotoInteractiveAsync($"/notes/{idA}");

            // A fetch of the trashed note would be a 404, which fails the session.
            await Expect(Ui.Tabs(s.Page).Locator(".jn-tab-label")).ToHaveTextAsync([titleA]);
            var stored = await StoredAsync(s.Page, app.Admin);
            Assert.NotNull(stored);
            Assert.DoesNotContain(idB.ToString(), stored);
        }, s);
    }

    [UiFact]
    public async Task A_tab_whose_note_goes_during_the_session_is_marked()
    {
        var tag = "t-" + Ui.Token();
        var titleB = Ui.Unique("Bravo");
        var idA = await app.SeedNoteAsync(app.Admin, Ui.Unique("Alpha"), "body of A", tag);
        var idB = await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        s.Allow(@"http 404: GET .*/api/notes/");
        s.Allow(@"console\.error: Failed to load resource: .*404");
        await UiSession.RunAsync(async () =>
        {
            await OpenWithBackgroundTabAsync(s, $"/notes/{idA}/edit", tag, titleB);
            await app.TrashNoteBehindTheAppAsync(app.Admin, idB);
            var missing = Ui.Tabs(s.Page).Locator(".jn-tab-missing");
            await Expect(missing).ToHaveCountAsync(0);

            // Renaming a note reloads the tree.
            var renamed = Ui.Unique("Renamed");
            await s.Page.GetByPlaceholder("Untitled note").FillAsync(renamed);
            await Expect(missing).ToHaveCountAsync(1);
            await Expect(missing.Locator(".jn-tab-label")).ToHaveTextAsync(titleB);
            await Expect(Ui.Tab(s.Page, titleB)).ToHaveAttributeAsync("title", "No longer available");
            await Expect(s.Page.Locator(".jn-status")).ToContainTextAsync("All changes saved");

            await Ui.Tab(s.Page, titleB).ClickAsync();
            await Expect(s.Page.GetByText("This note couldn't be found")).ToBeVisibleAsync();
            await Expect(missing).ToHaveCountAsync(1);
        }, s);
    }

    [UiFact]
    public async Task Each_user_of_a_browser_has_their_own_workspace()
    {
        var first = await CreateUserAsync();
        var second = await CreateUserAsync();
        var title = Ui.Unique("Mine");
        var id = await app.SeedNoteAsync(first, title, "body");

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await SignInAsync(s.Page, first);
            await s.GotoInteractiveAsync($"/notes/{id}");
            await Expect(Ui.Tab(s.Page, title)).ToBeVisibleAsync();

            await s.Context.ClearCookiesAsync();
            await SignInAsync(s.Page, second);
            await s.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await Expect(Ui.TabLabels(s.Page)).ToHaveTextAsync(["All notes"]);

            await s.Context.ClearCookiesAsync();
            await SignInAsync(s.Page, first);
            await Expect(Ui.Tab(s.Page, title)).ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task Sign_out_clears_the_workspace()
    {
        var user = await CreateUserAsync();
        var title = Ui.Unique("Forgotten");
        var id = await app.SeedNoteAsync(user, title, "body");

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await SignInAsync(s.Page, user);
            await s.GotoInteractiveAsync($"/notes/{id}");
            await Expect(Ui.Tab(s.Page, title)).ToBeVisibleAsync();
            await ToggleAsync(s.Page, "Toggle left sidebar");
            await Ui.ExpectRailAsync(s.Page, true);
            Assert.NotNull(await StoredAsync(s.Page, user));

            // The sidebar's account menu (here the rail's avatar).
            await Ui.AccountToggle(s.Page).ClickAsync();
            await Ui.MenuItem(s.Page, "Sign out").ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/login$"));
            Assert.Null(await StoredAsync(s.Page, user));

            await SignInAsync(s.Page, user);
            await s.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await Ui.ExpectRailAsync(s.Page, false);
            await Expect(Ui.TabLabels(s.Page)).ToHaveTextAsync(["All notes"]);

            // The same menu with the sidebar open as an overlay, below 900px.
            await s.GotoInteractiveAsync($"/notes/{id}");
            await Expect(Ui.Tab(s.Page, title)).ToBeVisibleAsync();
            Assert.NotNull(await StoredAsync(s.Page, user));
            await s.Page.SetViewportSizeAsync(800, 900);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Open sidebar" }).ClickAsync();
            await Ui.AccountToggle(s.Page).ClickAsync();
            await Ui.MenuItem(s.Page, "Sign out").ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/login$"));
            Assert.Null(await StoredAsync(s.Page, user));
        }, s);
    }

    [UiFact]
    public async Task Corrupt_or_unavailable_storage_is_harmless()
    {
        var title = Ui.Unique("Sturdy");
        var id = await app.SeedNoteAsync(app.Admin, title, "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            await s.Page.EvaluateAsync("k => localStorage.setItem(k, '{not json')", Key(app.Admin));

            await s.GotoInteractiveAsync("/");
            await Ui.ExpectRailAsync(s.Page, false);
            await Expect(Ui.TabLabels(s.Page)).ToHaveTextAsync(["All notes"]);
            // The page tab opened, so a readable workspace has replaced the corrupt one.
            await s.Page.WaitForFunctionAsync("k => localStorage.getItem(k) !== '{not json'", Key(app.Admin));
            var before = await StoredAsync(s.Page, app.Admin);
            using (var stored = JsonDocument.Parse(before!))
            {
                Assert.Equal("/", stored.RootElement.GetProperty("pageTabPath").GetString());
            }

            // Only JNotes' own keys: blazor.web.js writes to localStorage too, without catching anything.
            await s.Page.AddInitScriptAsync(
                """
                const setItem = Storage.prototype.setItem;
                Storage.prototype.setItem = function (key, value) {
                    if (key.startsWith('jnotes.')) {
                        throw new DOMException('full', 'QuotaExceededError');
                    }
                    setItem.call(this, key, value);
                };
                """);
            await s.GotoInteractiveAsync($"/notes/{id}");
            await Expect(Ui.Tab(s.Page, title)).ToBeVisibleAsync();
            await ToggleAsync(s.Page, "Toggle left sidebar");
            await Ui.ExpectRailAsync(s.Page, true);
            await ToggleAsync(s.Page, "Toggle left sidebar");
            await Ui.ExpectRailAsync(s.Page, false);
            Assert.Equal(before, await StoredAsync(s.Page, app.Admin)); // nothing could be written
        }, s);
    }

    [UiFact]
    public async Task A_workspace_that_could_not_be_read_is_not_overwritten()
    {
        var titleA = Ui.Unique("Kept");
        var titleB = Ui.Unique("Also kept");
        var tag = "t-" + Ui.Token();
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}");
            await Ui.Sidebar(s.Page).Locator("button[aria-expanded]").Filter(new() { HasText = tag }).ClickAsync();
            await CtrlClickAsync(Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = titleB, Exact = true }));
            await Expect(Ui.Tabs(s.Page).Locator(".jn-tab-label")).ToHaveTextAsync([titleA, titleB]);
            await ToggleAsync(s.Page, "Toggle right sidebar");
            await Expect(s.Page.Locator(".jn-right")).ToBeHiddenAsync();
            var stored = await StoredAsync(s.Page, app.Admin);
            Assert.NotNull(stored);

            // Asking storage fails (as a slow round trip on /settings would): the layout opens with its defaults ...
            await s.Page.AddInitScriptAsync(
                """
                let real;
                Object.defineProperty(window, 'jnotesWorkspace', {
                    configurable: true,
                    get() { return real; },
                    set(value) { real = value && { ...value, load() { throw new Error('storage unavailable'); } }; }
                });
                """);
            await s.GotoInteractiveAsync($"/notes/{idA}");
            await Expect(Ui.Tabs(s.Page).Locator(".jn-tab-label")).ToHaveTextAsync([titleA]); // only the URL's own tab
            await Expect(s.Page.Locator(".jn-right")).ToBeVisibleAsync();

            // ... and what the user does next doesn't replace what was stored.
            await ToggleAsync(s.Page, "Toggle left sidebar");
            await Ui.ExpectRailAsync(s.Page, true);
            await ToggleAsync(s.Page, "Toggle left sidebar");
            await Ui.ExpectRailAsync(s.Page, false);
            Assert.Equal(stored, await StoredAsync(s.Page, app.Admin));
        }, s);
    }

    [UiFact]
    public async Task Administration_shows_the_same_tabs()
    {
        var title = Ui.Unique("Across");
        var id = await app.SeedNoteAsync(app.Admin, title, "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}");
            await Expect(Ui.Tab(s.Page, title)).ToBeVisibleAsync();

            await s.GotoInteractiveAsync("/settings");
            var tab = Ui.Tab(s.Page, title);
            await Expect(tab).ToBeVisibleAsync();
            await Expect(Ui.Tab(s.Page, "Administration")).ToHaveAttributeAsync("aria-current", "page");
            await Expect(tab).Not.ToHaveAttributeAsync("aria-current", "page");

            await tab.ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{id}$"));
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = title, Level = 1 })).ToBeVisibleAsync();
            await Expect(Ui.Tab(s.Page, title)).ToHaveAttributeAsync("aria-current", "page");

            await s.GotoInteractiveAsync("/settings");
            await Ui.Tabs(s.Page).GetByRole(AriaRole.Button, new() { Name = $"Close {title}", Exact = true }).ClickAsync();
            await Expect(Ui.TabLabels(s.Page)).ToHaveTextAsync(["Administration"]);
            await Expect(s.Page).ToHaveURLAsync(new Regex("/settings$"));
            // In the circuit the write follows the render.
            await s.Page.WaitForFunctionAsync("([k, id]) => !localStorage.getItem(k).includes(id)", new[] { Key(app.Admin), id.ToString() });

            await s.GotoInteractiveAsync("/settings");
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Administration", Level = 1 })).ToBeVisibleAsync();
            await Expect(Ui.TabLabels(s.Page)).ToHaveTextAsync(["Administration"]);
        }, s);
    }

    // The shell renders late (it waits for the workspace), after the router's own FocusOnNavigate has found nothing.
    [UiFact]
    public async Task A_full_load_focuses_the_page_heading()
    {
        var title = Ui.Unique("Focus");
        var id = await app.SeedNoteAsync(app.Admin, title, "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
            await s.GotoInteractiveAsync("/");
            await Expect(Heading(s.Page, "All notes")).ToBeFocusedAsync();
            await s.Page.ReloadAsync();
            await Expect(Heading(s.Page, "All notes")).ToBeFocusedAsync();

            // Only that once: a later render of the layout (the theme following the system) leaves the focus alone.
            await s.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            var search = s.Page.GetByLabel("Search notes");
            await search.FocusAsync();
            await s.Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
            await Expect(Ui.Sidebar(s.Page).GetByRole(AriaRole.Button, new() { Name = "Switch theme" }))
                .ToHaveAttributeAsync("title", "Switch to light theme");
            await Expect(search).ToBeFocusedAsync();

            await s.GotoInteractiveAsync("/trash");
            await Expect(Heading(s.Page, "Trash")).ToBeFocusedAsync();
            await s.GotoInteractiveAsync("/account");
            await Expect(Heading(s.Page, "My account")).ToBeFocusedAsync();
            await s.GotoInteractiveAsync("/settings"); // the Server circuit
            await Expect(Heading(s.Page, "Administration")).ToBeFocusedAsync();

            // A note's heading waits for the note, and isn't focused when it arrives.
            await s.GotoInteractiveAsync($"/notes/{id}");
            await Expect(Heading(s.Page, title)).ToBeVisibleAsync();
            await Expect(Heading(s.Page, title)).Not.ToBeFocusedAsync();
        }, s);
    }

    private static ILocator Heading(IPage page, string name) =>
        page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true, Level = 1 });

    // A note shown, and a second one (found in the tag's folder) opened beside it.
    private static async Task OpenWithBackgroundTabAsync(UiSession s, string path, string tag, string backgroundTitle)
    {
        await s.GotoInteractiveAsync(path);
        await Ui.Sidebar(s.Page).GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^" + tag) }).ClickAsync();
        await CtrlClickAsync(Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = backgroundTitle, Exact = true }));
        await Expect(Ui.Tab(s.Page, backgroundTitle)).ToBeVisibleAsync();
    }

    private static Task CtrlClickAsync(ILocator link) => link.ClickAsync(new() { Modifiers = [KeyboardModifier.ControlOrMeta] });

    // The sidebar's or view header's toggle (the narrow-screen one is hidden at this width).
    private static Task ToggleAsync(IPage page, string name) =>
        page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true }).ClickAsync();

    private static string Key(UiUser user) => $"jnotes.workspace.v1.{user.Id}";

    private static Task<string?> StoredAsync(IPage page, UiUser user) =>
        page.EvaluateAsync<string?>("k => localStorage.getItem(k)", Key(user));

    private async Task<UiUser> CreateUserAsync()
    {
        var username = "tabs" + Ui.Token();
        var password = "pw-" + Guid.NewGuid().ToString("N");
        await using var scope = app.Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<IUserRepository>().CreateUserAsync(username, UserRole.Member, null, password);
        return new UiUser(account.Id, username, password, StorageState: null);
    }

    private static async Task SignInAsync(IPage page, UiUser user)
    {
        await page.GotoAsync("/login");
        await page.GetByLabel("Username").FillAsync(user.Username);
        await page.GetByLabel("Password").FillAsync(user.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await page.WaitForURLAsync(new Regex("^[^?#]*/$"));
        await Expect(Ui.NewNoteButton(page)).ToBeVisibleAsync();
    }
}
