using System.Text.RegularExpressions;
using JNotes.UiTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>
/// The one sidebar: icon + label rows, a footer with theme and the account, the version strip, and an icon-only rail when it is
/// collapsed. Tags and titles are unique per test, because the database is shared by the whole run.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class SidebarTests(UiAppFixture app, ITestOutputHelper output)
{
    private static readonly ViewportSize Wide = new() { Width = 1280, Height = 800 };

    [UiFact]
    public async Task There_is_no_ribbon_and_each_row_has_an_icon_and_label()
    {
        var title = Ui.Unique("Iconic");
        await app.SeedNoteAsync(app.Admin, title, "body", "t-" + Ui.Token());

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            await Expect(s.Page.Locator(".jn-ribbon")).ToHaveCountAsync(0);
            await Ui.ExpectRailAsync(s.Page, false);

            var sidebar = Ui.Sidebar(s.Page);
            await Expect(sidebar.GetByRole(AriaRole.Button, new() { Name = "Recent", Exact = true })).ToBeVisibleAsync();

            ILocator[] rows =
            [
                Ui.NewNoteButton(s.Page),
                sidebar.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"^All notes( \d+)?$") }),
                sidebar.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"^Shared with me( \d+)?$") }),
                sidebar.GetByRole(AriaRole.Button, new() { Name = "Recent", Exact = true }),
                sidebar.GetByRole(AriaRole.Button, new() { Name = "Tags", Exact = true }),
                sidebar.GetByRole(AriaRole.Link, new() { Name = "Trash", Exact = true }),
                sidebar.GetByRole(AriaRole.Button, new() { Name = "Switch theme", Exact = true }),
                Ui.AccountToggle(s.Page),
            ];
            // The account row's icon is the avatar.
            foreach (var row in rows)
            {
                await Expect(row.Locator("svg, .jn-avatar").First).ToBeVisibleAsync();
                await Expect(row.Locator(".jn-row-name")).ToBeVisibleAsync();
            }

            // The tags are inside their group, below "All tags".
            await Expect(sidebar.GetByRole(AriaRole.Group, new() { Name = "Tags", Exact = true })
                .GetByRole(AriaRole.Link, new() { Name = "All tags", Exact = true })).ToBeVisibleAsync();

            // Administration is only in the account menu, even for an admin.
            await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = "Administration", Exact = true })).ToHaveCountAsync(0);

            // The version strip is the sidebar's bottom edge and lines up with the status bar, expanded and as a rail.
            await ExpectVersionStripLevelWithStatusBarAsync(s.Page);
            await Ui.SidebarToggle(s.Page).ClickAsync();
            await Ui.ExpectRailAsync(s.Page, true);
            await ExpectVersionStripLevelWithStatusBarAsync(s.Page);
        }, s);
    }

    private static async Task ExpectVersionStripLevelWithStatusBarAsync(IPage page)
    {
        var version = await page.Locator(".jn-version").BoundingBoxAsync();
        var status = await page.Locator(".jn-status").BoundingBoxAsync();
        Assert.NotNull(version);
        Assert.NotNull(status);
        Assert.Equal(status.Y, version.Y, 1);
        Assert.Equal(status.Height, version.Height, 1);
    }

    [UiFact]
    public async Task The_rail_keeps_every_destination_with_tooltips()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            await Ui.SidebarToggle(s.Page).ClickAsync();
            await Ui.ExpectRailAsync(s.Page, true);

            var sidebar = Ui.Sidebar(s.Page);
            foreach (var name in new[] { "All notes", "Shared with me", "Trash", "New note" })
            {
                var link = sidebar.GetByRole(AriaRole.Link, new() { Name = name, Exact = true });
                await Expect(link).ToBeVisibleAsync();
                await Expect(link).ToHaveAttributeAsync("title", name);
                await ExpectLabelHiddenAsync(link);
            }

            await Expect(sidebar.GetByRole(AriaRole.Button, new() { Name = "Tags", Exact = true })).ToHaveAttributeAsync("title", "Tags");

            // A link icon still navigates, and the sidebar stays a rail.
            await sidebar.GetByRole(AriaRole.Link, new() { Name = "Trash", Exact = true }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/trash$"));
            await Ui.ExpectRailAsync(s.Page, true);

            await s.GotoInteractiveAsync("/shared");
            await Ui.ExpectRailAsync(s.Page, true);
            await Expect(Ui.NewNoteButton(s.Page)).ToHaveCountAsync(1);
        }, s);
    }

    [UiFact]
    public async Task A_group_icon_in_the_rail_expands_the_sidebar_and_opens_the_group()
    {
        var tag = "t-" + Ui.Token();
        var title = Ui.Unique("Grouped");
        await app.SeedNoteAsync(app.Admin, title, "body", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            var sidebar = Ui.Sidebar(s.Page);
            var recent = sidebar.GetByRole(AriaRole.Button, new() { Name = "Recent", Exact = true });
            await Expect(recent).ToBeVisibleAsync();
            await Ui.SidebarToggle(s.Page).ClickAsync();
            await Ui.ExpectRailAsync(s.Page, true);
            await Expect(recent).ToHaveAttributeAsync("aria-expanded", "false");

            await recent.ClickAsync();
            await Ui.ExpectRailAsync(s.Page, false);
            await Expect(recent).ToHaveAttributeAsync("aria-expanded", "true");
            await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = title, Exact = true })).ToBeVisibleAsync();
            await Expect(recent).ToBeFocusedAsync();

            await Ui.SidebarToggle(s.Page).ClickAsync();
            await Ui.ExpectRailAsync(s.Page, true);
            var folder = sidebar.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^" + tag) });
            await Expect(folder).ToHaveCountAsync(0);
            await sidebar.GetByRole(AriaRole.Button, new() { Name = "Tags", Exact = true }).ClickAsync();
            await Ui.ExpectRailAsync(s.Page, false);
            await Expect(folder).ToBeVisibleAsync();

            await s.Page.ReloadAsync();
            await Ui.ExpectRailAsync(s.Page, false);
            await Expect(folder).ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task The_rail_search_icon_expands_and_focuses_search()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            await Ui.SidebarToggle(s.Page).ClickAsync();
            await Ui.ExpectRailAsync(s.Page, true);

            await Ui.Sidebar(s.Page).GetByRole(AriaRole.Button, new() { Name = "Search notes", Exact = true }).ClickAsync();

            await Ui.ExpectRailAsync(s.Page, false);
            var field = Ui.Sidebar(s.Page).GetByRole(AriaRole.Textbox, new() { Name = "Search notes", Exact = true });
            await Expect(field).ToBeFocusedAsync();
            var term = "zz" + Ui.Token();
            await s.Page.Keyboard.TypeAsync(term);
            await s.Page.Keyboard.PressAsync("Enter");
            await s.Page.WaitForURLAsync(new Regex(@"/\?q=" + term + "$"));
        }, s);
    }

    [UiFact]
    public async Task The_tags_group_collapses_and_is_remembered()
    {
        var tag = "t-" + Ui.Token();
        await app.SeedNoteAsync(app.Admin, Ui.Unique("Tagged"), "body", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            var sidebar = Ui.Sidebar(s.Page);
            var tags = sidebar.GetByRole(AriaRole.Button, new() { Name = "Tags", Exact = true });
            var allTags = sidebar.GetByRole(AriaRole.Link, new() { Name = "All tags", Exact = true });
            var folder = sidebar.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^" + tag) });
            await Expect(tags).ToHaveAttributeAsync("aria-expanded", "true");
            await Expect(allTags).ToBeVisibleAsync();
            await Expect(folder).ToBeVisibleAsync();

            await tags.ClickAsync();
            await Expect(tags).ToHaveAttributeAsync("aria-expanded", "false");
            await Expect(allTags).ToHaveCountAsync(0);
            await Expect(folder).ToHaveCountAsync(0);

            await s.GotoInteractiveAsync("/");
            await Expect(tags).ToHaveAttributeAsync("aria-expanded", "false");
            await Expect(allTags).ToHaveCountAsync(0);

            await tags.ClickAsync();
            await Expect(tags).ToHaveAttributeAsync("aria-expanded", "true");
            await Expect(folder).ToBeVisibleAsync();
            await s.Page.ReloadAsync();
            await Expect(tags).ToHaveAttributeAsync("aria-expanded", "true");
        }, s);
    }

    [UiFact]
    public async Task The_rail_works_in_the_Administration_circuit()
    {
        var title = Ui.Unique("Circuit");
        await app.SeedNoteAsync(app.Admin, title, "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/settings");
            var sidebar = Ui.Sidebar(s.Page);
            var recent = sidebar.GetByRole(AriaRole.Button, new() { Name = "Recent", Exact = true });
            await Expect(recent).ToBeVisibleAsync();

            // The skip link is still first, and the sidebar's toggle is the next stop.
            await s.Page.Locator(".jn-skip").FocusAsync();
            await s.Page.Keyboard.PressAsync("Tab");
            await Expect(Ui.SidebarToggle(s.Page)).ToBeFocusedAsync();

            await Ui.SidebarToggle(s.Page).ClickAsync();
            await Ui.ExpectRailAsync(s.Page, true);

            await recent.ClickAsync();
            await Ui.ExpectRailAsync(s.Page, false);
            await Expect(recent).ToHaveAttributeAsync("aria-expanded", "true");
            await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = title, Exact = true })).ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task A_narrow_overlay_ignores_the_desktop_rail()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            await Ui.SidebarToggle(s.Page).ClickAsync();
            await Ui.ExpectRailAsync(s.Page, true);

            await s.Page.SetViewportSizeAsync(800, 900);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Open sidebar" }).ClickAsync();

            var sidebar = Ui.Sidebar(s.Page);
            var allNotes = sidebar.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"^All notes( \d+)?$") });
            await Expect(allNotes).ToBeVisibleAsync();
            await Expect(allNotes.Locator(".jn-row-name")).ToBeVisibleAsync();
            await Expect(Ui.SidebarToggle(s.Page)).ToBeHiddenAsync();

            // The groups act as in the expanded sidebar: Tags closes.
            var tags = sidebar.GetByRole(AriaRole.Button, new() { Name = "Tags", Exact = true });
            await Expect(tags).ToHaveAttributeAsync("aria-expanded", "true");
            await tags.ClickAsync();
            await Expect(tags).ToHaveAttributeAsync("aria-expanded", "false");

            await s.Page.Keyboard.PressAsync("Escape");
            await Expect(sidebar).ToBeHiddenAsync();

            await s.Page.SetViewportSizeAsync(1280, 800);
            await Ui.ExpectRailAsync(s.Page, true);
        }, s);
    }

    // The label stays in the accessibility tree but takes no room: a clipped 1px box.
    private static async Task ExpectLabelHiddenAsync(ILocator row)
    {
        var width = await row.Locator(".jn-row-name").EvaluateAsync<double>("e => e.getBoundingClientRect().width");
        Assert.True(width <= 1, $"The label is {width}px wide in the rail.");
    }
}
