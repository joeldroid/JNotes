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
