using System.Text.RegularExpressions;
using JNotes.UiTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>
/// The page tab: the one tab, first in the strip, that every page that isn't a note shares. Each test's browser context
/// starts with no stored workspace.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class PageTabTests(UiAppFixture app, ITestOutputHelper output)
{
    private static readonly ViewportSize Wide = new() { Width = 1280, Height = 800 };

    [UiFact]
    public async Task Pages_that_are_not_notes_share_one_tab_at_the_start()
    {
        var title = Ui.Unique("Alpha");
        var id = await app.SeedNoteAsync(app.Admin, title, "body of A");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}");
            await ExpectTabsAsync(s.Page, title);
            await Expect(Ui.PageTab(s.Page)).ToHaveCountAsync(0);

            await Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = "Trash", Exact = true }).ClickAsync();
            await ExpectTabsAsync(s.Page, "Trash", title);
            await Expect(Ui.Tabs(s.Page).Locator(".jn-tab").First).ToHaveClassAsync(new Regex(@"\bjn-tab-page\b"));
            await Expect(Ui.Tab(s.Page, "Trash")).ToHaveAttributeAsync("aria-current", "page");
            await Expect(s.Page.Locator(".jn-tab-remembered .jn-tab-label")).ToHaveTextAsync(title);

            await Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = "Shared with me" }).ClickAsync();
            await ExpectTabsAsync(s.Page, "Shared with me", title);
            await Expect(Ui.PageTab(s.Page)).ToHaveCountAsync(1);

            var search = Ui.Sidebar(s.Page).GetByLabel("Search notes");
            await search.FillAsync(Ui.Token());
            await search.PressAsync("Enter");
            await ExpectTabsAsync(s.Page, "Search", title);

            await Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = "All tags", Exact = true }).ClickAsync();
            await ExpectTabsAsync(s.Page, "Tags", title);

            await Ui.Tab(s.Page, title).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{id}$"));
            await Expect(Ui.Tab(s.Page, "Tags")).Not.ToHaveAttributeAsync("aria-current", "page");

            await Ui.Tab(s.Page, "Tags").ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/tags$"));
            await Expect(Ui.Tab(s.Page, "Tags")).ToHaveAttributeAsync("aria-current", "page");

            await Ui.AccountToggle(s.Page).ClickAsync();
            await Ui.MenuItem(s.Page, "My account").ClickAsync();
            await ExpectTabsAsync(s.Page, "My account", title);
        }, s);
    }

    [UiFact]
    public async Task Closing_the_page_tab()
    {
        var tag = "pt" + Ui.Token();
        var titleA = Ui.Unique("Alpha");
        var titleB = Ui.Unique("Bravo");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        var idB = await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            var trash = Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = "Trash", Exact = true });

            await s.GotoInteractiveAsync($"/notes/{idA}");
            await Ui.Sidebar(s.Page).GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^" + tag) }).ClickAsync();
            await CtrlClickAsync(SidebarNote(s.Page, titleB));
            await ExpectTabsAsync(s.Page, titleA, titleB);
            await trash.ClickAsync();
            await ExpectTabsAsync(s.Page, "Trash", titleA, titleB);

            // Shown: back to the note tab it remembered.
            await CloseButton(s.Page, "Trash").ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idA}$"));
            await ExpectTabsAsync(s.Page, titleA, titleB);

            // It comes back at the start.
            await Ui.Tab(s.Page, titleB).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idB}$"));
            await Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = "All notes" }).ClickAsync();
            await ExpectTabsAsync(s.Page, "All notes", titleA, titleB);

            // Not shown, from the keyboard: the focus goes to the close button now in its place.
            await Ui.Tab(s.Page, titleB).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idB}$"));
            await CloseButton(s.Page, "All notes").FocusAsync();
            await s.Page.Keyboard.PressAsync("Enter");
            await ExpectTabsAsync(s.Page, titleA, titleB);
            await Expect(CloseButton(s.Page, titleA)).ToBeFocusedAsync();
            await Expect(s.Page).ToHaveURLAsync(new Regex($"/notes/{idB}$"));

            await trash.ClickAsync();
            await ExpectTabsAsync(s.Page, "Trash", titleA, titleB);
            await Ui.Tab(s.Page, titleB).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idB}$"));
            await CloseButton(s.Page, titleB).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idA}$"));
            await ExpectTabsAsync(s.Page, "Trash", titleA);

            // The last note tab: the page tab is what is left, and alone it has no close button.
            await CloseButton(s.Page, titleA).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/trash$"));
            await ExpectTabsAsync(s.Page, "Trash");
            await Expect(CloseButton(s.Page, "Trash")).ToHaveCountAsync(0);

            await CtrlClickAsync(SidebarNote(s.Page, titleA));
            await ExpectTabsAsync(s.Page, "Trash", titleA);
            await Ui.Tab(s.Page, titleA).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idA}$"));
            await Ui.Tab(s.Page, "Trash").ClickAsync(new() { Button = MouseButton.Middle });
            await ExpectTabsAsync(s.Page, titleA);
            await Expect(s.Page).ToHaveURLAsync(new Regex($"/notes/{idA}$"));
            Assert.Single(s.Context.Pages);
        }, s);
    }

    // Administration is a page like the others, so every way into and out of it stays in the app.
    [UiFact]
    public async Task Administration_is_an_ordinary_page_tab()
    {
        var title = Ui.Unique("Alpha");
        var id = await app.SeedNoteAsync(app.Admin, title, "body of A");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            var noteHeading = s.Page.GetByRole(AriaRole.Heading, new() { Name = title, Level = 1 });
            var adminHeading = s.Page.GetByRole(AriaRole.Heading, new() { Name = "Administration", Level = 1 });

            await s.GotoInteractiveAsync($"/notes/{id}");
            await Expect(noteHeading).ToBeVisibleAsync();
            await s.GotoInteractiveAsync("/settings");
            var mark = await Ui.MarkDocumentAsync(s.Page);
            await ExpectTabsAsync(s.Page, "Administration", title);
            await Expect(Ui.Tab(s.Page, "Administration")).ToHaveAttributeAsync("aria-current", "page");

            await Ui.Tab(s.Page, title).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{id}$"));
            await Expect(noteHeading).ToBeVisibleAsync();

            await Ui.Tab(s.Page, "Administration").ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/settings$"));
            await Expect(adminHeading).ToBeVisibleAsync();
            await s.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);

            await CloseButton(s.Page, "Administration").ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{id}$"));
            await Expect(noteHeading).ToBeVisibleAsync();
            await ExpectTabsAsync(s.Page, title);

            // Closing the last note tab lands on Administration in the app. Its tab was closed above, so it comes back through
            // the account menu.
            await Ui.AccountToggle(s.Page).ClickAsync();
            await s.Page.GetByRole(AriaRole.Menuitem, new() { Name = "Administration", Exact = true }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/settings$"));
            await Ui.Tab(s.Page, title).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{id}$"));
            await Expect(noteHeading).ToBeVisibleAsync();
            await CloseButton(s.Page, title).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/settings$"));
            await Expect(adminHeading).ToBeVisibleAsync();
            await ExpectTabsAsync(s.Page, "Administration");
            await Ui.ExpectSameDocumentAsync(s.Page, mark);
        }, s);
    }

    [UiFact]
    public async Task The_page_tab_is_remembered_without_its_query()
    {
        var title = Ui.Unique("Alpha");
        var id = await app.SeedNoteAsync(app.Admin, title, "body of A");
        var token = Ui.Token();
        var tagToken = "q" + Ui.Token();

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/?q=zz{token}");
            await ExpectTabsAsync(s.Page, "Search");
            Assert.DoesNotContain(token, await WaitForStoredAsync(s.Page, "\"pageTabPath\":\"/\""));

            await s.GotoInteractiveAsync($"/tags?path={tagToken}");
            await ExpectTabsAsync(s.Page, tagToken);
            Assert.DoesNotContain(tagToken, await WaitForStoredAsync(s.Page, "\"pageTabPath\":\"/tags\""));

            await s.GotoInteractiveAsync($"/notes/{id}");
            await ExpectTabsAsync(s.Page, "Tags", title);
            await Expect(Ui.Tab(s.Page, "Tags")).ToHaveAttributeAsync("href", "/tags");

            await CloseButton(s.Page, "Tags").ClickAsync();
            await WaitForStoredAsync(s.Page, "\"pageTabPath\":null");
            await s.GotoInteractiveAsync($"/notes/{id}");
            await ExpectTabsAsync(s.Page, title);
        }, s);
    }

    // The stored workspace, once it contains this.
    private async Task<string> WaitForStoredAsync(IPage page, string expected)
    {
        var key = $"jnotes.workspace.v1.{app.Admin.Id}";
        await page.WaitForFunctionAsync("([k, text]) => (localStorage.getItem(k) ?? '').includes(text)", new[] { key, expected });
        return (await page.EvaluateAsync<string?>("k => localStorage.getItem(k)", key))!;
    }

    private static Task ExpectTabsAsync(IPage page, params string[] labels) => Expect(Ui.TabLabels(page)).ToHaveTextAsync(labels);

    private static ILocator CloseButton(IPage page, string label) =>
        Ui.Tabs(page).GetByRole(AriaRole.Button, new() { Name = $"Close {label}", Exact = true });

    private static ILocator SidebarNote(IPage page, string title) =>
        Ui.Sidebar(page).GetByRole(AriaRole.Link, new() { Name = title, Exact = true });

    private static Task CtrlClickAsync(ILocator link) => link.ClickAsync(new() { Modifiers = [KeyboardModifier.ControlOrMeta] });
}
