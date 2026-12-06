using System.Text.RegularExpressions;
using JNotes.UiTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>Keyboard and focus behaviour of the app's own dialog, menu and combobox components.</summary>
[Collection(UiCollection.Name)]
public sealed class ShellTests(UiAppFixture app, ITestOutputHelper output)
{
    [UiFact]
    public async Task Dialog_closes_on_Escape_and_returns_focus()
    {
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Dialog"), "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}");
            // Opened from a menu item, which is gone with its menu: focus returns to the menu's button.
            var more = s.Page.GetByRole(AriaRole.Button, new() { Name = "More actions" });
            await Ui.MoreActionsAsync(s.Page);
            await Ui.MenuItem(s.Page, "Share").ClickAsync();
            var dialog = s.Page.Locator("dialog[open]");
            await Expect(dialog).ToHaveCountAsync(1);

            await s.Page.Keyboard.PressAsync("Escape");

            await Expect(dialog).ToHaveCountAsync(0);
            await Expect(more).ToBeFocusedAsync();
        }, s);
    }

    [UiFact]
    public async Task Account_menu_is_keyboard_operable()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            var avatar = s.Page.Locator(".jn-ribbon .jn-account-toggle");
            await avatar.FocusAsync();
            await s.Page.Keyboard.PressAsync("Enter");

            var myAccount = s.Page.GetByRole(AriaRole.Menuitem, new() { Name = "My account", Exact = true });
            await Expect(myAccount).ToBeFocusedAsync();
            await s.Page.Keyboard.PressAsync("ArrowDown");
            await Expect(s.Page.GetByRole(AriaRole.Menuitem, new() { Name = "Administration", Exact = true })).ToBeFocusedAsync();

            await s.Page.Keyboard.PressAsync("Escape");

            await Expect(myAccount).ToBeHiddenAsync();
            await Expect(avatar).ToBeFocusedAsync();

            // A client-side navigation from the menu closes it (the layout survives, so nothing else would).
            await s.Page.Keyboard.PressAsync("Enter");
            await Expect(myAccount).ToBeFocusedAsync();
            await s.Page.Keyboard.PressAsync("Enter");
            await s.Page.WaitForURLAsync(new Regex("/account$"));
            await Expect(myAccount).ToBeHiddenAsync();
        }, s);
    }

    [UiFact]
    public async Task Skip_link_is_first_and_moves_the_focus_to_the_page()
    {
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Skipped"), "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            // Both hosts: the WebAssembly notes UI and Administration's circuit.
            foreach (var path in new[] { $"/notes/{id}", "/settings" })
            {
                await s.GotoInteractiveAsync(path);
                var skip = s.Page.GetByRole(AriaRole.Link, new() { Name = "Skip to content", Exact = true });
                Assert.True(await s.Page.EvaluateAsync<bool>(
                    "() => document.querySelector('.jn-shell a, .jn-shell button') === document.querySelector('.jn-skip')"));
                await Expect(skip).ToHaveCSSAsync("clip-path", "inset(50%)"); // off-screen until focused

                await skip.FocusAsync();
                await Expect(skip).ToHaveCSSAsync("clip-path", "none");
                await s.Page.Keyboard.PressAsync("Enter");

                await Expect(s.Page.Locator("main.jn-page")).ToBeFocusedAsync();
                Assert.EndsWith(path, new Uri(s.Page.Url).AbsolutePath); // no navigation, no fragment
                Assert.DoesNotContain('#', s.Page.Url);
            }
        }, s);
    }

    [UiFact]
    public async Task Tag_combobox_works_by_keyboard()
    {
        var tag = $"tag-{Ui.Token()}";

        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/notes/new");
            var input = s.Page.GetByRole(AriaRole.Combobox, new() { Name = "Tags" });
            await input.PressSequentiallyAsync(tag);
            var addNew = s.Page.GetByRole(AriaRole.Option, new() { Name = $"Add new tag “{tag}”" });
            await Expect(addNew).ToBeVisibleAsync();
            await input.PressAsync("ArrowDown");
            await Expect(addNew).ToHaveAttributeAsync("aria-selected", "true");
            await input.PressAsync("Enter");

            await Expect(s.Page.Locator(".jn-tag-input .jn-tag")).ToHaveTextAsync(tag);
            await Expect(input).ToHaveValueAsync("");
            await Expect(input).ToBeFocusedAsync();
        }, s);
    }

    [UiFact]
    public async Task Keys_stay_in_the_browser_and_Escape_closes_the_sidebar_overlay_in_the_circuit()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });

        // Every event Blazor Server dispatches to .NET is a websocket frame naming this method.
        var dispatched = 0;
        s.Page.WebSocket += (_, socket) => socket.FrameSent += (_, frame) =>
        {
            if (frame.Binary is { } bytes && bytes.AsSpan().IndexOf("DispatchEventAsync"u8) >= 0)
            {
                Interlocked.Increment(ref dispatched);
            }
        };

        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/settings");
            var input = s.Page.Locator("#new-username");
            await input.FocusAsync();
            await s.Page.WaitForTimeoutAsync(500);

            // Shift raises keydown and keyup only, and with no overlay open Escape has nothing to close.
            var before = Volatile.Read(ref dispatched);
            for (var i = 0; i < 5; i++)
            {
                await s.Page.Keyboard.PressAsync("Shift");
            }

            await s.Page.Keyboard.PressAsync("Escape");
            await s.Page.WaitForTimeoutAsync(1000);
            Assert.Equal(before, Volatile.Read(ref dispatched));

            // The count does see events.
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Toggle left sidebar" }).ClickAsync();
            await Expect(s.Page.Locator(".jn-sidebar")).ToBeHiddenAsync();
            Assert.True(Volatile.Read(ref dispatched) > before, "No dispatched event was seen for a click.");

            await s.Page.SetViewportSizeAsync(800, 900);
            await s.GotoInteractiveAsync("/settings");
            await ExpectEscapeClosesAsync(s.Page, "Open sidebar", s.Page.Locator(".jn-sidebar"));
        }, s);
    }

    [UiFact]
    public async Task Escape_closes_both_narrow_overlays_without_taking_it_from_a_dialog()
    {
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Overlays"), "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 800, Height = 900 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}");
            var left = s.Page.Locator(".jn-sidebar");
            var right = s.Page.Locator(".jn-right");
            await ExpectEscapeClosesAsync(s.Page, "Open sidebar", left);
            await ExpectEscapeClosesAsync(s.Page, "Toggle right sidebar", right);

            // From the search box, which handles keys of its own.
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Open sidebar" }).ClickAsync();
            await left.GetByLabel("Search notes").ClickAsync();
            await s.Page.Keyboard.PressAsync("Escape");
            await Expect(left).ToBeHiddenAsync();

            // With a dialog opened from the overlay, one Escape closes both.
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Toggle right sidebar" }).ClickAsync();
            await right.GetByRole(AriaRole.Button, new() { Name = "Manage sharing" }).ClickAsync();
            var dialog = s.Page.Locator("dialog[open]");
            await Expect(dialog).ToHaveCountAsync(1);
            await s.Page.Keyboard.PressAsync("Escape");
            await Expect(dialog).ToHaveCountAsync(0);
            await Expect(right).ToBeHiddenAsync();
            await Expect(s.Page.Locator(".jn-scrim")).ToBeHiddenAsync();
        }, s);
    }

    private static async Task ExpectEscapeClosesAsync(IPage page, string opener, ILocator overlay)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = opener }).ClickAsync();
        await Expect(overlay).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(overlay).ToBeHiddenAsync();
        await Expect(page.Locator(".jn-scrim")).ToBeHiddenAsync();
    }

    [UiFact]
    public async Task Administration_dialogs_open_in_the_circuit()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/settings");
            var row = s.Page.GetByRole(AriaRole.Row)
                .Filter(new() { Has = s.Page.GetByRole(AriaRole.Cell, new() { Name = "bob", Exact = true }) });
            var edit = row.GetByRole(AriaRole.Button, new() { Name = "Edit profile" });
            await edit.ClickAsync();
            var dialog = s.Page.Locator("dialog[open]");
            await Expect(dialog.GetByRole(AriaRole.Heading, new() { Name = "Edit profile for bob" })).ToBeVisibleAsync();

            await s.Page.Keyboard.PressAsync("Escape");

            await Expect(dialog).ToHaveCountAsync(0);
            await Expect(edit).ToBeFocusedAsync();
        }, s);
    }
}
