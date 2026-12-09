using System.Text.RegularExpressions;
using JNotes.UiTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>
/// The WebAssembly pages and /settings (a Server circuit) share one layout, and a link between the two modes must be a
/// full page load into the other mode: this is the boundary D3/D4 of the plan rely on.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class RenderModeBoundaryTests(UiAppFixture app, ITestOutputHelper output)
{
    [UiFact]
    public async Task Administration_is_reached_from_the_account_menu_and_links_back_into_the_notes_UI()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            var sockets = new List<string>();
            var wasmRequests = new List<string>();
            s.Page.WebSocket += (_, ws) => sockets.Add(ws.Url);
            s.Page.Request += (_, request) =>
            {
                if (request.Url.Contains(".wasm", StringComparison.Ordinal))
                {
                    wasmRequests.Add(request.Url);
                }
            };

            await s.GotoInteractiveAsync("/");
            Assert.NotEmpty(wasmRequests); // the notes UI runs in the browser...
            Assert.DoesNotContain(sockets, url => url.Contains("/_blazor", StringComparison.Ordinal)); // ...with no circuit

            await Ui.AccountToggle(s.Page).ClickAsync();
            await s.Page.GetByRole(AriaRole.Menuitem, new() { Name = "Administration", Exact = true }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/settings$"));
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Administration", Level = 1 })).ToBeVisibleAsync();
            Assert.Contains(sockets, url => url.Contains("/_blazor", StringComparison.Ordinal)); // Administration is a Server circuit

            // The shared layout works inside the Server circuit: the sidebar's All notes link leaves it for the WebAssembly UI.
            await Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = "All notes" }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("^[^?#]*/$"));
            await Expect(Ui.NewNoteButton(s.Page)).ToBeVisibleAsync();
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Administration", Level = 1 })).ToHaveCountAsync(0);
        }, s);
    }

    [UiFact]
    public async Task Search_from_Administration_lands_on_the_notes_list_in_the_browser()
    {
        var token = Ui.Token();
        var title = Ui.Unique("Boundary");
        await app.SeedNoteAsync(app.Admin, title, $"body with zebra{token}");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/settings");
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Administration", Level = 1 })).ToBeVisibleAsync();

            var search = s.Page.GetByRole(AriaRole.Textbox, new() { Name = "Search notes" });
            await search.FillAsync($"zebra{token}");
            await search.PressAsync("Enter");

            await s.Page.WaitForURLAsync(new Regex($@"/\?q=zebra{token}$"));
            await Expect(s.Page.Locator(".jn-note-item").GetByText(title)).ToBeVisibleAsync();
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Administration", Level = 1 })).ToHaveCountAsync(0);
        }, s);
    }

    [UiFact]
    public async Task The_sidebar_shows_the_version_and_links_to_all_tags_in_both_render_modes()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            // A test build is the unreleased version; a released image shows its tag.
            var version = Ui.Sidebar(s.Page).Locator(".jn-version");
            await s.GotoInteractiveAsync("/");
            await Expect(version).ToHaveTextAsync("version: 0.0.0-dev");

            await s.GotoInteractiveAsync("/settings");
            await Expect(version).ToHaveTextAsync("version: 0.0.0-dev");

            await Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = "All tags", Exact = true }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/tags$"));
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Tags", Level = 1 })).ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task A_member_never_sees_Administration()
    {
        await using var s = await UiSession.StartAsync(app, app.Bob, output);
        // No Allow lines: the Admin-only route answers a signed-in Member with a redirect to /access-denied, not a 4xx.
        await UiSession.RunAsync(async () =>
        {
            await s.Page.GotoAsync("/settings");
            // Scoped to the page: the page tab is labelled "Access denied" too.
            var content = s.Page.Locator("main.jn-page");
            await Expect(content.GetByText("Access denied").Or(content.GetByText("You are not authorized to view this page."))).ToBeVisibleAsync();
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Administration" })).ToHaveCountAsync(0);
        }, s);
    }
}
