using System.Text.RegularExpressions;
using JNotes.Core.Sharing;
using JNotes.UiTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>The note tabs above the view header. Each test's browser context starts with no stored workspace.</summary>
[Collection(UiCollection.Name)]
public sealed class NoteTabsTests(UiAppFixture app, ITestOutputHelper output)
{
    private static readonly ViewportSize Wide = new() { Width = 1280, Height = 800 };

    [UiFact]
    public async Task A_plain_click_replaces_the_tab_and_a_modified_click_adds_one()
    {
        var tag = "nt" + Ui.Token();
        var titleA = Ui.Unique("Alpha");
        var titleB = Ui.Unique("Bravo");
        var titleC = Ui.Unique("Charlie");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        var idB = await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);
        await app.SeedNoteAsync(app.Admin, titleC, "body of C");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}");
            await ExpectTabsAsync(s.Page, titleA);

            await OpenFolderAsync(s.Page, tag);
            await SidebarNote(s.Page, titleB).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idB}$"));
            await ExpectTabsAsync(s.Page, titleB);

            await CtrlClickAsync(SidebarNote(s.Page, titleA));
            await ExpectTabsAsync(s.Page, titleB, titleA);
            await Expect(s.Page).ToHaveURLAsync(new Regex($"/notes/{idB}$"));
            await Expect(Ui.Tab(s.Page, titleB)).ToHaveAttributeAsync("aria-current", "page");
            Assert.Single(s.Context.Pages);

            await Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = "All notes" }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex(@"^[^?#]*/$"));
            await ExpectTabsAsync(s.Page, "All notes", titleB, titleA);
            await Expect(Ui.Tab(s.Page, "All notes")).ToHaveAttributeAsync("aria-current", "page");
            await s.Page.Locator("a.jn-note-link").Filter(new() { HasText = titleC }).ClickAsync(new() { Button = MouseButton.Middle });
            await ExpectTabsAsync(s.Page, "All notes", titleB, titleA, titleC);
            await Expect(s.Page).ToHaveURLAsync(new Regex(@"^[^?#]*/$"));
            Assert.Single(s.Context.Pages);

            await Ui.Tab(s.Page, titleA).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idA}$"));
            await Expect(s.Page.Locator(".note-view .markdown-preview")).ToContainTextAsync("body of A");
            await ExpectTabsAsync(s.Page, "All notes", titleB, titleA, titleC);
        }, s);
    }

    [UiFact]
    public async Task Tabs_close_with_the_button_or_a_middle_click()
    {
        var tag = "nt" + Ui.Token();
        var titleA = Ui.Unique("Alpha");
        var titleB = Ui.Unique("Bravo");
        var titleC = Ui.Unique("Charlie");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        var idB = await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);
        var idC = await app.SeedNoteAsync(app.Admin, titleC, "body of C", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}");
            await OpenFolderAsync(s.Page, tag);
            await CtrlClickAsync(SidebarNote(s.Page, titleB));
            await ExpectTabsAsync(s.Page, titleA, titleB);
            await CtrlClickAsync(SidebarNote(s.Page, titleC)); // at the right end, not beside the active tab
            await ExpectTabsAsync(s.Page, titleA, titleB, titleC);
            await Ui.Tab(s.Page, titleB).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idB}$"));

            // The shown tab, in the middle: its right neighbour is shown.
            await CloseButton(s.Page, titleB).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idC}$"));
            await ExpectTabsAsync(s.Page, titleA, titleC);

            // A middle-click is a mouse close, so the focus stays where it was rather than moving into the strip.
            await Ui.SidebarToggle(s.Page).FocusAsync();
            await Ui.Tab(s.Page, titleA).ClickAsync(new() { Button = MouseButton.Middle });
            await ExpectTabsAsync(s.Page, titleC);
            await s.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await Expect(Ui.SidebarToggle(s.Page)).ToBeFocusedAsync();
            await Expect(s.Page).ToHaveURLAsync(new Regex($"/notes/{idC}$"));
            Assert.Single(s.Context.Pages);

            await CloseButton(s.Page, titleC).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex(@"^[^?#]*/$"));
            await ExpectTabsAsync(s.Page, "All notes");
            await Expect(CloseButton(s.Page, "All notes")).ToHaveCountAsync(0);
        }, s);
    }

    [UiFact]
    public async Task Closing_a_tab_with_the_keyboard_keeps_the_focus_in_the_strip()
    {
        var tag = "nt" + Ui.Token();
        var titleA = Ui.Unique("Alpha");
        var titleB = Ui.Unique("Bravo");
        var titleC = Ui.Unique("Charlie");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);
        await app.SeedNoteAsync(app.Admin, titleC, "body of C", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}");
            await OpenFolderAsync(s.Page, tag);
            await CtrlClickAsync(SidebarNote(s.Page, titleB));
            await CtrlClickAsync(SidebarNote(s.Page, titleC));
            await ExpectTabsAsync(s.Page, titleA, titleB, titleC);

            // A tab that isn't shown: the right neighbour's close button takes the focus.
            await CloseButton(s.Page, titleB).FocusAsync();
            await s.Page.Keyboard.PressAsync("Enter");
            await ExpectTabsAsync(s.Page, titleA, titleC);
            await Expect(CloseButton(s.Page, titleC)).ToBeFocusedAsync();

            // The last tab: the left one.
            await s.Page.Keyboard.PressAsync("Enter");
            await ExpectTabsAsync(s.Page, titleA);
            await Expect(CloseButton(s.Page, titleA)).ToBeFocusedAsync();
            await Expect(s.Page).ToHaveURLAsync(new Regex($"/notes/{idA}$"));
        }, s);
    }

    [UiFact]
    public async Task Switching_tabs_keeps_typing()
    {
        var tag = "nt" + Ui.Token();
        var titleB = Ui.Unique("Bravo");
        var idA = await app.SeedNoteAsync(app.Admin, Ui.Unique("Alpha"), "body of A", tag);
        var idB = await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}/edit");
            await OpenFolderAsync(s.Page, tag);
            await CtrlClickAsync(SidebarNote(s.Page, titleB));
            await Expect(Ui.Tab(s.Page, titleB)).ToBeVisibleAsync();

            var marker = "typed " + Ui.Token();
            await s.Page.GetByLabel("Note body").FillAsync("body of A\n\n" + marker);
            await Ui.Tab(s.Page, titleB).ClickAsync(); // inside the debounce

            await s.Page.WaitForURLAsync(new Regex($"/notes/{idB}$"));
            await app.ReadNoteFileEventuallyAsync(app.Admin, idA, file => file.Contains(marker, StringComparison.Ordinal));
        }, s);
    }

    [UiFact]
    public async Task Typing_during_an_autosave_survives_a_tab_switch()
    {
        var tag = "nt" + Ui.Token();
        var titleB = Ui.Unique("Bravo");
        var idA = await app.SeedNoteAsync(app.Admin, Ui.Unique("Alpha"), "body of A", tag);
        var idB = await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}/edit");
            await OpenFolderAsync(s.Page, tag);
            await CtrlClickAsync(SidebarNote(s.Page, titleB));
            await Expect(Ui.Tab(s.Page, titleB)).ToBeVisibleAsync();

            var save = new Regex($"/api/notes/{idA}$");
            var release = await Ui.HoldRequestsAsync(s.Page, "PUT", save);
            var body = s.Page.GetByLabel("Note body");
            var status = s.Page.Locator(".jn-status");
            await body.FillAsync("body of A one");
            await Expect(status).ToContainTextAsync("Saving…");
            await body.FillAsync("body of A one two"); // while the first save is in flight

            await s.Page.RunAndWaitForResponseAsync(
                () =>
                {
                    release.SetResult();
                    return Task.CompletedTask;
                },
                r => r.Request.Method == "PUT" && save.IsMatch(r.Url));
            await Expect(status).Not.ToContainTextAsync("Saving…"); // the page has taken the response in
            await Ui.Tab(s.Page, titleB).ClickAsync(); // before the second debounce

            await s.Page.WaitForURLAsync(new Regex($"/notes/{idB}$"));
            await app.ReadNoteFileEventuallyAsync(app.Admin, idA, file => file.Contains("one two", StringComparison.Ordinal));
        }, s);
    }

    [UiFact]
    public async Task Each_tab_keeps_its_mode()
    {
        var tag = "nt" + Ui.Token();
        var titleA = Ui.Unique("Alpha");
        var titleB = Ui.Unique("Bravo");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        var idB = await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}/edit");
            await OpenFolderAsync(s.Page, tag);
            await CtrlClickAsync(SidebarNote(s.Page, titleB));

            for (var round = 0; round < 2; round++)
            {
                await Ui.Tab(s.Page, titleB).ClickAsync();
                await s.Page.WaitForURLAsync(new Regex($"/notes/{idB}$"));
                await Expect(s.Page.Locator(".note-view .markdown-preview")).ToContainTextAsync("body of B");

                await Ui.Tab(s.Page, titleA).ClickAsync();
                await s.Page.WaitForURLAsync(new Regex($"/notes/{idA}/edit$"));
                await Expect(s.Page.GetByLabel("Note body")).ToHaveValueAsync("body of A");
            }
        }, s);
    }

    [UiFact]
    public async Task A_draft_has_its_own_tab()
    {
        var tag = "nt" + Ui.Token();
        var titleA = Ui.Unique("Alpha");
        var titleC = Ui.Unique("Charlie");
        var titleNew = Ui.Unique("Written");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        var idC = await app.SeedNoteAsync(app.Admin, titleC, "body of C", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}");
            await OpenFolderAsync(s.Page, tag);
            await CtrlClickAsync(SidebarNote(s.Page, titleC));
            await ExpectTabsAsync(s.Page, titleA, titleC);

            // At the right end, though the first tab is the active one.
            await Ui.NewNoteButton(s.Page).ClickAsync();
            await ExpectTabsAsync(s.Page, titleA, titleC, "New note");
            await Expect(Ui.Tab(s.Page, "New note")).ToHaveAttributeAsync("aria-current", "page");

            await s.Page.GetByPlaceholder("Untitled note").FillAsync(titleNew);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/notes/[0-9a-f-]{36}$"));
            await ExpectTabsAsync(s.Page, titleA, titleC, titleNew);

            await Ui.Tab(s.Page, titleA).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idA}$"));
            await Ui.NewNoteButton(s.Page).ClickAsync();
            await ExpectTabsAsync(s.Page, titleA, titleC, titleNew, "New note");
            var body = s.Page.GetByLabel("Note body");
            await body.FillAsync("not to be lost by accident");

            await CloseButton(s.Page, "New note").ClickAsync();
            await Expect(s.Page.GetByText("Discard this new note?")).ToBeVisibleAsync();
            await Ui.ConfirmDialogAsync(s.Page, "Keep editing");
            await Expect(s.Page.GetByText("Discard this new note?")).ToBeHiddenAsync();
            await ExpectTabsAsync(s.Page, titleA, titleC, titleNew, "New note");
            await Expect(s.Page).ToHaveURLAsync(new Regex("/notes/new$"));
            await Expect(body).ToHaveValueAsync("not to be lost by accident");

            // Its tab's close button goes to the neighbour, here on the left, not back to the tab it was opened from.
            await CloseButton(s.Page, "New note").ClickAsync();
            await Ui.ConfirmDialogAsync(s.Page, "Discard");
            await s.Page.WaitForURLAsync(new Regex("/notes/(?!" + idA + "|" + idC + ")[0-9a-f-]{36}$"));
            await ExpectTabsAsync(s.Page, titleA, titleC, titleNew);
            await Expect(Ui.Tab(s.Page, titleNew)).ToHaveAttributeAsync("aria-current", "page");

            // The draft's own Discard goes to the list, which remembers the tab the draft was opened from.
            await Ui.Tab(s.Page, titleA).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idA}$"));
            await Ui.NewNoteButton(s.Page).ClickAsync();
            await s.Page.GetByLabel("Note body").FillAsync("also given up");
            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Discard", Exact = true }).ClickAsync();
            await Ui.ConfirmDialogAsync(s.Page, "Discard");
            await s.Page.WaitForURLAsync(new Regex(@"^[^?#]*/$"));
            await ExpectTabsAsync(s.Page, "All notes", titleA, titleC, titleNew);
            await Expect(s.Page.Locator(".jn-tab-remembered .jn-tab-label")).ToHaveTextAsync(titleA);
        }, s);
    }

    [UiFact]
    public async Task Move_to_Trash_and_Leave_close_the_tab()
    {
        var tag = "nt" + Ui.Token();
        var titleA = Ui.Unique("Alpha");
        var titleB = Ui.Unique("Bravo");
        var titleShared = Ui.Unique("Lent");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);
        var idShared = await app.SeedNoteAsync(app.Admin, titleShared, "for bob to read");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<INoteShareRepository>()
                .UpsertAsync(app.Admin.Id, idShared, app.Bob.Id, NoteSharePermission.Read, DateTimeOffset.UtcNow);
        }

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await using var bob = await UiSession.StartAsync(app, app.Bob, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}");
            await OpenFolderAsync(s.Page, tag);
            await CtrlClickAsync(SidebarNote(s.Page, titleB));
            await ExpectTabsAsync(s.Page, titleA, titleB);

            await Ui.MoreActionsAsync(s.Page);
            await Ui.MenuItem(s.Page, "Move to Trash").ClickAsync();
            await Ui.ConfirmDialogAsync(s.Page, "Move to Trash");
            await s.Page.WaitForURLAsync(new Regex(@"^[^?#]*/$"));
            await ExpectTabsAsync(s.Page, "All notes", titleB);

            await bob.GotoInteractiveAsync($"/notes/{idShared}");
            await ExpectTabsAsync(bob.Page, titleShared);
            await Ui.MoreActionsAsync(bob.Page);
            await Ui.MenuItem(bob.Page, "Leave").ClickAsync();
            await Ui.ConfirmDialogAsync(bob.Page, "Leave");
            await bob.Page.WaitForURLAsync(new Regex("/shared$"));
            await ExpectTabsAsync(bob.Page, "Shared with me");
        }, s, bob);
    }

    [UiFact]
    public async Task Renaming_a_note_renames_its_tab()
    {
        var title = Ui.Unique("Before");
        var renamed = Ui.Unique("After");
        var id = await app.SeedNoteAsync(app.Admin, title, "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}/edit");
            await ExpectTabsAsync(s.Page, title);

            await s.Page.GetByPlaceholder("Untitled note").FillAsync(renamed);
            await ExpectTabsAsync(s.Page, renamed);
            await s.Page.GetByPlaceholder("Untitled note").FillAsync("");
            await ExpectTabsAsync(s.Page, "Untitled");
            await s.Page.GetByPlaceholder("Untitled note").FillAsync(renamed);
            await ExpectTabsAsync(s.Page, renamed);
            await app.ReadNoteFileEventuallyAsync(app.Admin, id, file => file.Contains(renamed, StringComparison.Ordinal));
            await Expect(s.Page.Locator(".jn-status")).ToContainTextAsync("All changes saved");
        }, s);
    }

    [UiFact]
    public async Task The_strip_is_hidden_on_a_narrow_screen()
    {
        var title = Ui.Unique("Narrow");
        var id = await app.SeedNoteAsync(app.Admin, title, "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 800, Height = 900 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}");
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = title, Level = 1 })).ToBeVisibleAsync();
            await Expect(Ui.Tabs(s.Page)).ToBeHiddenAsync();

            await s.Page.SetViewportSizeAsync(1280, 800);
            await Expect(Ui.Tabs(s.Page)).ToBeVisibleAsync();
            await ExpectTabsAsync(s.Page, title);
        }, s);
    }

    // At 1280px the strip is 972px on a list and 712px beside a note's right sidebar; tabs are at least 120px: eight fit
    // on a list, five on a note page.
    [UiFact]
    public async Task A_new_tab_that_does_not_fit_closes_the_leftmost()
    {
        var (tag, titles, ids) = await SeedManyAsync(13);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{ids[0]}");
            await OpenFolderAsync(s.Page, tag);
            for (var i = 1; i <= 4; i++)
            {
                await CtrlClickAsync(SidebarNote(s.Page, titles[i]));
            }

            await ExpectTabsAsync(s.Page, titles[..5]);
            await ExpectNoOverflowAsync(s.Page);

            // The leftmost is the active one, so the next goes.
            await CtrlClickAsync(SidebarNote(s.Page, titles[5]));
            await ExpectTabsAsync(s.Page, [titles[0], .. titles[2..6]]);
            await ExpectNoOverflowAsync(s.Page);
            await Expect(s.Page).ToHaveURLAsync(new Regex($"/notes/{ids[0]}$"));
            await Expect(Ui.Tab(s.Page, titles[0])).ToHaveAttributeAsync("aria-current", "page");
            await Expect(Ui.Tab(s.Page, titles[5])).ToBeInViewportAsync(new() { Ratio = 1 });

            // Several at once: each counts the ones before it.
            await SidebarNote(s.Page, titles[6]).EvaluateAsync(
                """
                (first, others) => {
                    const links = [first, ...others.map(t => document.querySelector(`.jn-sidebar a[title="${t}"]`))];
                    for (const a of links) {
                        a.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, ctrlKey: true }));
                    }
                }
                """, titles[7..9]);
            await ExpectTabsAsync(s.Page, [titles[0], .. titles[5..9]]);

            // A narrower strip closes nothing, neither on a resize nor on a reload: it scrolls.
            await s.Page.SetViewportSizeAsync(1100, 800); // 532px: four fit
            await ExpectOverflowAsync(s.Page);
            await ExpectTabsAsync(s.Page, [titles[0], .. titles[5..9]]);
            await s.GotoInteractiveAsync($"/notes/{ids[0]}");
            await Expect(Ui.Tab(s.Page, titles[0])).ToHaveAttributeAsync("aria-current", "page");
            await ExpectOverflowAsync(s.Page);
            await ExpectTabsAsync(s.Page, [titles[0], .. titles[5..9]]);

            // Until the next new tab, which closes as many as it takes.
            await CtrlClickAsync(SidebarNote(s.Page, titles[9]));
            await ExpectTabsAsync(s.Page, [titles[0], .. titles[7..10]]);
            await ExpectNoOverflowAsync(s.Page);

            // Replacing and activating aren't new tabs.
            await s.Page.SetViewportSizeAsync(1000, 800); // 432px: three fit
            await Ui.Tab(s.Page, titles[8]).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{ids[8]}$"));
            await SidebarNote(s.Page, titles[12]).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{ids[12]}$"));
            await ExpectTabsAsync(s.Page, titles[0], titles[7], titles[12], titles[9]);
        }, s);
    }

    // The strip's width counts as it is when New note is clicked. On a list that is wide, and the note page's right
    // sidebar, which narrows it a moment later, closes nothing. There are eight slots at 972px, one of them the page tab's.
    [UiFact]
    public async Task A_new_note_from_a_list_is_measured_before_the_right_sidebar()
    {
        var (tag, titles, _) = await SeedManyAsync(8);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            await OpenFolderAsync(s.Page, tag);
            foreach (var title in titles[..6])
            {
                await CtrlClickAsync(SidebarNote(s.Page, title));
            }

            await ExpectTabsAsync(s.Page, ["All notes", .. titles[..6]]);
            await ExpectNoOverflowAsync(s.Page); // 972px holds eight

            // The page tab, six and a draft: eight fit, nothing closes, though the strip then overflows beside the right sidebar.
            await Ui.NewNoteButton(s.Page).ClickAsync();
            await Expect(s.Page.Locator(".jn-right")).ToBeVisibleAsync();
            await ExpectTabsAsync(s.Page, ["All notes", .. titles[..6], "New note"]);
            await ExpectOverflowAsync(s.Page);
            await Expect(Ui.Tab(s.Page, "New note")).ToHaveAttributeAsync("aria-current", "page");
            await Expect(Ui.Tab(s.Page, "New note")).ToBeInViewportAsync(new() { Ratio = 1 });

            // Without a draft the list has room for a seventh note, which then fills it.
            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Discard", Exact = true }).ClickAsync();
            await Expect(s.Page.Locator(".jn-right")).ToBeHiddenAsync();
            await CtrlClickAsync(SidebarNote(s.Page, titles[6]));
            await ExpectTabsAsync(s.Page, ["All notes", .. titles[..7]]);
            await ExpectNoOverflowAsync(s.Page);

            // A full list closes one for the draft, and no more once the right sidebar has narrowed the strip.
            await Ui.NewNoteButton(s.Page).ClickAsync();
            await Expect(s.Page.Locator(".jn-right")).ToBeVisibleAsync();
            await ExpectTabsAsync(s.Page, ["All notes", .. titles[1..7], "New note"]);
            await Expect(Ui.Tab(s.Page, "New note")).ToBeInViewportAsync(new() { Ratio = 1 });
        }, s);
    }

    [UiFact]
    public async Task A_new_note_from_a_note_page_closes_tabs_to_fit_its_narrower_strip()
    {
        var (tag, titles, ids) = await SeedManyAsync(5);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{ids[0]}");
            await OpenFolderAsync(s.Page, tag);
            foreach (var title in titles[1..])
            {
                await CtrlClickAsync(SidebarNote(s.Page, title));
            }

            await ExpectTabsAsync(s.Page, titles); // 712px holds five

            await Ui.NewNoteButton(s.Page).ClickAsync();
            await Expect(Ui.Tab(s.Page, "New note")).ToHaveAttributeAsync("aria-current", "page");
            await ExpectTabsAsync(s.Page, [titles[0], .. titles[2..], "New note"]); // the tab it came from stays
            await ExpectNoOverflowAsync(s.Page);
        }, s);
    }

    [UiFact]
    public async Task A_narrow_screen_closes_nothing_for_room_and_Administration_measures_like_a_list()
    {
        var (tag, titles, _) = await SeedManyAsync(9);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            await OpenFolderAsync(s.Page, tag);
            foreach (var title in titles[..7])
            {
                await CtrlClickAsync(SidebarNote(s.Page, title));
            }

            await ExpectTabsAsync(s.Page, ["All notes", .. titles[..7]]);

            // Below 900px the strip is hidden, so there is nothing to measure.
            await s.Page.SetViewportSizeAsync(800, 900);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Open sidebar" }).ClickAsync();
            await Ui.NewNoteButton(s.Page).ClickAsync();
            await Expect(s.Page.GetByPlaceholder("Untitled note")).ToBeVisibleAsync();
            await s.Page.SetViewportSizeAsync(1280, 800);
            await ExpectTabsAsync(s.Page, ["All notes", .. titles[..7], "New note"]);

            // A full load of Administration closes nothing; from there, as on a list, a new tab makes its own room.
            await s.GotoInteractiveAsync("/settings");
            await ExpectTabsAsync(s.Page, ["Administration", .. titles[..7]]);
            var capacity = await s.Page.EvaluateAsync<int>(
                "() => { const strip = document.querySelector('.jn-tabs'); " +
                "return Math.floor(strip.clientWidth / parseFloat(getComputedStyle(strip.querySelector('.jn-tab')).minWidth)); }");
            Assert.InRange(capacity, 2, titles.Length); // too narrow for the page tab and all nine notes
            await CtrlClickAsync(SidebarNote(s.Page, titles[7]));
            await CtrlClickAsync(SidebarNote(s.Page, titles[8]));
            // The page tab stays first; the leftmost note tabs were closed.
            await ExpectTabsAsync(s.Page, ["Administration", .. titles[^(capacity - 1)..]]);
            await Expect(Ui.Tab(s.Page, titles[0])).ToHaveCountAsync(0);
            await ExpectNoOverflowAsync(s.Page);
            await Expect(Ui.Tab(s.Page, titles[8])).ToBeInViewportAsync(new() { Ratio = 1 });
        }, s);
    }

    private async Task<(string Tag, string[] Titles, Guid[] Ids)> SeedManyAsync(int count)
    {
        var tag = "nt" + Ui.Token();
        var token = Ui.Token();
        // Numbered, so the folder lists them in order.
        var titles = Enumerable.Range(0, count).Select(i => $"Tab {i:00} {token}").ToArray();
        var ids = new Guid[count];
        for (var i = 0; i < count; i++)
        {
            ids[i] = await app.SeedNoteAsync(app.Admin, titles[i], "body", tag);
        }

        return (tag, titles, ids);
    }

    private static Task ExpectNoOverflowAsync(IPage page) =>
        page.WaitForFunctionAsync("() => { const s = document.querySelector('.jn-tabs'); return s.scrollWidth <= s.clientWidth; }");

    private static Task ExpectOverflowAsync(IPage page) =>
        page.WaitForFunctionAsync("() => { const s = document.querySelector('.jn-tabs'); return s.scrollWidth > s.clientWidth; }");

    private static Task ExpectTabsAsync(IPage page, params string[] labels) =>
        Expect(Ui.Tabs(page).Locator(".jn-tab-label")).ToHaveTextAsync(labels);

    private static ILocator CloseButton(IPage page, string label) =>
        Ui.Tabs(page).GetByRole(AriaRole.Button, new() { Name = $"Close {label}", Exact = true });

    private static Task OpenFolderAsync(IPage page, string tag) =>
        Ui.Sidebar(page).GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^" + tag) }).ClickAsync();

    private static ILocator SidebarNote(IPage page, string title) =>
        Ui.Sidebar(page).GetByRole(AriaRole.Link, new() { Name = title, Exact = true });

    private static Task CtrlClickAsync(ILocator link) => link.ClickAsync(new() { Modifiers = [KeyboardModifier.ControlOrMeta] });
}
