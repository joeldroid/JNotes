using System.Text.RegularExpressions;
using JNotes.Core.Sharing;
using JNotes.UiTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>The note page: Reading and Source, the right sidebar, and the shell around it on a narrow screen.</summary>
[Collection(UiCollection.Name)]
public sealed class NotePageTests(UiAppFixture app, ITestOutputHelper output)
{
    [UiFact]
    public async Task Ctrl_E_toggles_and_keeps_unsaved_typing()
    {
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Toggle"), "original body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}/edit");
            var body = s.Page.GetByLabel("Note body");
            await Expect(body).ToHaveValueAsync("original body");

            var marker = "typed " + Ui.Token();
            var text = "original body\n\n" + marker;
            await body.FillAsync(text);
            await s.Page.Keyboard.PressAsync("Control+e"); // before the autosave debounce has fired

            await s.Page.WaitForURLAsync(new Regex($"/notes/{id}$"));
            await Expect(s.Page.Locator(".note-view .markdown-preview")).ToContainTextAsync(marker);
            await Expect(body).ToBeHiddenAsync();

            await s.Page.Keyboard.PressAsync("Control+e");
            await s.Page.WaitForURLAsync(new Regex($"/notes/{id}/edit$"));
            await Expect(body).ToBeVisibleAsync();
            await Expect(body).ToHaveValueAsync(text);

            // The same textarea throughout, so its undo history is intact.
            await body.FocusAsync();
            await body.PressAsync("ControlOrMeta+z");
            await Expect(body).ToHaveValueAsync("original body");
            await body.PressAsync("ControlOrMeta+Shift+z");
            await Expect(body).ToHaveValueAsync(text);

            await Expect(s.Page.Locator(".jn-status")).ToContainTextAsync("All changes saved");
            await app.ReadNoteFileEventuallyAsync(app.Admin, id, file => file.Contains(marker, StringComparison.Ordinal));
        }, s);
    }

    [UiFact]
    public async Task Read_recipient_cannot_enter_source()
    {
        var title = Ui.Unique("Read only");
        var id = await app.SeedNoteAsync(app.Admin, title, "for your eyes");
        await ShareAsync(id, app.Bob, NoteSharePermission.Read);

        await using var bob = await UiSession.StartAsync(app, app.Bob, output);
        await UiSession.RunAsync(async () =>
        {
            await bob.GotoInteractiveAsync($"/notes/{id}/edit");
            await Expect(bob.Page).ToHaveURLAsync(new Regex($"/notes/{id}$"));
            await Expect(bob.Page.GetByRole(AriaRole.Heading, new() { Name = title, Level = 1 })).ToBeVisibleAsync();
            await Expect(bob.Page.Locator(".jn-right-panels")).ToContainTextAsync("Shared by admin");
            await Expect(bob.Page.GetByRole(AriaRole.Link, new() { Name = "Edit", Exact = true })).ToHaveCountAsync(0);
            await Expect(bob.Page.GetByLabel("Note body")).ToHaveCountAsync(0);

            await bob.Page.Keyboard.PressAsync("Control+e");
            await bob.Page.WaitForTimeoutAsync(500);
            await Expect(bob.Page).ToHaveURLAsync(new Regex($"/notes/{id}$"));
            await Expect(bob.Page.GetByLabel("Note body")).ToHaveCountAsync(0);

            // A client-side navigation to the edit route is turned back too.
            await bob.Page.EvaluateAsync("path => Blazor.navigateTo(path)", $"/notes/{id}/edit");
            await Expect(bob.Page).ToHaveURLAsync(new Regex($"/notes/{id}$"));
            await Expect(bob.Page.GetByLabel("Note body")).ToHaveCountAsync(0);

            await Ui.MoreActionsAsync(bob.Page);
            await Expect(Ui.MenuItem(bob.Page, "Leave")).ToBeVisibleAsync();
            await Expect(Ui.MenuItem(bob.Page, "Share")).ToHaveCountAsync(0);
            await Expect(Ui.MenuItem(bob.Page, "Move to Trash")).ToHaveCountAsync(0);
            await Ui.MenuItem(bob.Page, "Leave").ClickAsync();
            await Ui.ConfirmDialogAsync(bob.Page, "Leave");
            await bob.Page.WaitForURLAsync(new Regex("/shared$"));
            await Expect(bob.Page.Locator(".jn-note-item").Filter(new() { HasText = title })).ToHaveCountAsync(0);
        }, bob);
    }

    [UiFact]
    public async Task Draft_can_preview_before_save()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/notes/new");
            var status = s.Page.Locator(".jn-status");
            await Expect(status).ToContainTextAsync("0 words");
            await s.Page.GetByLabel("Note body").FillAsync("## Plan\n\nsome **draft** text");
            await Expect(status).ToContainTextAsync("5 words");
            await Expect(s.Page.Locator(".jn-right-panels").GetByRole(AriaRole.Button, new() { Name = "Plan" })).ToBeVisibleAsync();

            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Read", Exact = true }).ClickAsync();
            await Expect(s.Page.Locator(".note-view .markdown-preview strong")).ToHaveTextAsync("draft");
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Untitled note", Level = 1 })).ToBeVisibleAsync();
            await Expect(s.Page).ToHaveURLAsync(new Regex("/notes/new$"));
            await Expect(status).ToContainTextAsync("Not saved yet");

            // Save without a title goes back to Source, where the message is.
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await Expect(s.Page.GetByText("Give the note a title before saving.")).ToBeVisibleAsync();
            await Expect(s.Page.GetByLabel("Note body")).ToHaveValueAsync("## Plan\n\nsome **draft** text");

            await s.Page.Keyboard.PressAsync("Control+e");
            await Expect(s.Page.Locator(".note-view .markdown-preview strong")).ToHaveTextAsync("draft");

            // Discard still asks, from Reading too.
            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Discard" }).ClickAsync();
            await Ui.ConfirmDialogAsync(s.Page, "Discard");
            await s.Page.WaitForURLAsync(new Regex(@"^[^?#]*/$"));
        }, s);
    }

    [UiFact]
    public async Task Switching_notes_resets_per_note_state()
    {
        var tag = "sw" + Ui.Token();
        var titleA = Ui.Unique("First");
        var titleB = Ui.Unique("Second");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "body of A", tag);
        var idB = await app.SeedNoteAsync(app.Admin, titleB, "body of B", tag);

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}/edit");
            var body = s.Page.GetByLabel("Note body");
            await Expect(body).ToHaveValueAsync("body of A");
            await body.PressSequentiallyAsync("typed ");
            await Ui.WaitForAutosaveAsync(s.Page);

            var sidebar = Ui.Sidebar(s.Page);
            await sidebar.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^" + tag) }).ClickAsync();
            await sidebar.GetByRole(AriaRole.Link, new() { Name = titleB }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{idB}$"));
            await Expect(s.Page.Locator(".note-view .markdown-preview")).ToContainTextAsync("body of B");

            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Edit", Exact = true }).ClickAsync();
            await Expect(body).ToHaveValueAsync("body of B");
            await body.FocusAsync();
            await body.PressAsync("ControlOrMeta+z");
            await s.Page.WaitForTimeoutAsync(1500); // past the debounce: anything undo brought back would be saved by now
            await Expect(body).ToHaveValueAsync("body of B");

            var fileB = await app.ReadNoteFileEventuallyAsync(app.Admin, idB, _ => true);
            Assert.DoesNotContain("body of A", fileB);
            await app.ReadNoteFileEventuallyAsync(app.Admin, idA, file => file.Contains("typed", StringComparison.Ordinal));
        }, s);
    }

    [UiFact]
    public async Task Outline_click_scrolls_to_heading()
    {
        var filler = string.Join("\n\n", Enumerable.Range(1, 80).Select(i => $"paragraph {i}"));
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Long"), $"# Start\n\n{filler}\n\n## Target\n\nthe end\n\n{filler}");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}");
            var target = s.Page.Locator(".markdown-preview h2");
            await Expect(target).ToHaveAttributeAsync("id", "jn-h-1");
            await Expect(target).Not.ToBeInViewportAsync();

            var entry = s.Page.Locator(".jn-right-panels").GetByRole(AriaRole.Button, new() { Name = "Target" });
            await entry.ClickAsync();
            await Expect(target).ToBeInViewportAsync();

            // In Source the caret goes to the heading's line.
            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Edit", Exact = true }).ClickAsync();
            await Expect(s.Page.GetByLabel("Note body")).ToBeVisibleAsync();
            await entry.ClickAsync();
            await Expect(s.Page.GetByLabel("Note body")).ToBeFocusedAsync();
            var caretLine = await s.Page.GetByLabel("Note body").EvaluateAsync<string>(
                "t => t.value.slice(t.selectionStart).split('\\n')[0]");
            Assert.Equal("## Target", caretLine);
        }, s);
    }

    [UiTheory]
    [InlineData(true)] // the textarea grows with its text, and the page scrolls
    [InlineData(false)] // a browser without field-sizing: the textarea scrolls inside itself
    public async Task Outline_click_in_Source_brings_the_heading_line_into_view(bool fieldSizing)
    {
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Sections"), SectionedBody(30));

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}/edit");
            var body = s.Page.GetByLabel("Note body");
            await Expect(body).ToBeVisibleAsync();
            if (!fieldSizing)
            {
                await s.Page.AddStyleTagAsync(new() { Content = ".note-editor-textarea { field-sizing: fixed !important; }" });
            }

            Assert.Equal(!fieldSizing, await body.EvaluateAsync<bool>("t => t.scrollHeight > t.clientHeight + 1"));

            // Down, further down, and back up.
            foreach (var section in new[] { 12, 27, 2 })
            {
                await s.Page.Locator(".jn-right-panels").GetByRole(AriaRole.Button, new() { Name = $"Section {section}", Exact = true }).ClickAsync();
                await ExpectCaretLineInViewAsync(body, $"## Section {section}");
            }
        }, s);
    }

    [UiFact]
    public async Task Outline_pick_closes_the_narrow_overlay()
    {
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Narrow outline"), SectionedBody(30));

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 390, Height = 844 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}/edit");
            var body = s.Page.GetByLabel("Note body");
            await Expect(body).ToBeVisibleAsync();
            var right = s.Page.Locator(".jn-right");
            var toggle = s.Page.GetByRole(AriaRole.Button, new() { Name = "Toggle right sidebar" });

            await toggle.ClickAsync();
            await right.GetByRole(AriaRole.Button, new() { Name = "Section 12", Exact = true }).ClickAsync();
            await Expect(right).ToBeHiddenAsync();
            await Expect(s.Page.Locator(".jn-scrim")).ToBeHiddenAsync();
            await Expect(toggle).ToHaveAttributeAsync("aria-pressed", "false");
            await ExpectCaretLineInViewAsync(body, "## Section 12");

            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Read", Exact = true }).ClickAsync();
            var heading = s.Page.GetByRole(AriaRole.Heading, new() { Name = "Section 20", Exact = true, Level = 2 });
            await Expect(heading).Not.ToBeInViewportAsync();
            await toggle.ClickAsync();
            await right.GetByRole(AriaRole.Button, new() { Name = "Section 20", Exact = true }).ClickAsync();
            await Expect(right).ToBeHiddenAsync();
            await Expect(heading).ToBeInViewportAsync();
        }, s);
    }

    [UiFact]
    public async Task Right_sidebar_toggle_and_mobile_overlays()
    {
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Panels"), "# One\n\nbody");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}");
            var right = s.Page.Locator(".jn-right");
            var left = s.Page.Locator(".jn-sidebar");
            var toggle = s.Page.GetByRole(AriaRole.Button, new() { Name = "Toggle right sidebar" });
            await Expect(right).ToBeVisibleAsync();
            await Expect(toggle).ToHaveAttributeAsync("aria-pressed", "true");
            await toggle.ClickAsync();
            await Expect(right).ToBeHiddenAsync();
            await Expect(toggle).ToHaveAttributeAsync("aria-pressed", "false");
            await toggle.ClickAsync();
            await Expect(right).ToBeVisibleAsync();

            // A page without a right sidebar has neither the column nor the toggle.
            await Ui.Sidebar(s.Page).GetByRole(AriaRole.Link, new() { Name = "All notes" }).ClickAsync();
            await Expect(right).ToBeHiddenAsync();
            await Expect(toggle).ToHaveCountAsync(0);

            await s.Page.SetViewportSizeAsync(800, 900);
            await s.GotoInteractiveAsync($"/notes/{id}");
            await Expect(left).ToBeHiddenAsync();
            await Expect(right).ToBeHiddenAsync();

            // A click on the part of the scrim that neither overlay covers.
            var scrim = s.Page.Locator(".jn-scrim");
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Open sidebar" }).ClickAsync();
            await Expect(left).ToBeVisibleAsync();
            await scrim.ClickAsync(new() { Position = new() { X = 700, Y = 400 } });
            await Expect(left).ToBeHiddenAsync();

            await toggle.ClickAsync();
            await Expect(right).ToBeVisibleAsync();
            await Expect(right).ToContainTextAsync("Outline");
            await scrim.ClickAsync(new() { Position = new() { X = 100, Y = 400 } });
            await Expect(right).ToBeHiddenAsync();

            await toggle.ClickAsync();
            await Expect(right).ToBeVisibleAsync();
            await right.GetByRole(AriaRole.Button, new() { Name = "Manage sharing" }).FocusAsync();
            await s.Page.Keyboard.PressAsync("Escape");
            await Expect(right).ToBeHiddenAsync();
        }, s);
    }

    [UiFact]
    public async Task Every_sidebar_action_is_reachable_on_a_narrow_screen()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 800, Height = 900 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            await Expect(s.Page.Locator(".jn-ribbon")).ToHaveCountAsync(0);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Open sidebar" }).ClickAsync();

            var sidebar = Ui.Sidebar(s.Page);
            await Expect(Ui.NewNoteButton(s.Page)).ToBeVisibleAsync();
            await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = "All notes" })).ToBeVisibleAsync();
            await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = "Shared with me" })).ToBeVisibleAsync();
            await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = "Trash", Exact = true })).ToBeVisibleAsync();
            await Expect(sidebar.GetByRole(AriaRole.Button, new() { Name = "Tags", Exact = true })).ToBeVisibleAsync();
            await Expect(sidebar.GetByRole(AriaRole.Button, new() { Name = "Switch theme" })).ToBeVisibleAsync();

            // Touch targets: the footer's rows.
            var targets = await sidebar.Locator(".jn-sidebar-foot > button").AllAsync();
            Assert.Equal(2, targets.Count); // theme, account
            foreach (var target in targets)
            {
                await AssertTouchTargetAsync(target);
            }

            await Ui.AccountToggle(s.Page).ClickAsync();
            await Expect(Ui.MenuItem(s.Page, "My account")).ToBeVisibleAsync();
            await Expect(Ui.MenuItem(s.Page, "Administration")).ToBeVisibleAsync();
            await Expect(Ui.MenuItem(s.Page, "Sign out")).ToBeVisibleAsync();
            foreach (var name in new[] { "My account", "Administration", "Sign out" })
            {
                await AssertTouchTargetAsync(Ui.MenuItem(s.Page, name));
            }
        }, s);
    }

    private static async Task AssertTouchTargetAsync(ILocator target)
    {
        var box = await target.BoundingBoxAsync();
        Assert.NotNull(box);
        var name = await target.InnerTextAsync();
        Assert.True(box.Height >= 40 && box.Width >= 40, $"'{name}' is {box.Width} x {box.Height}");
    }

    // Sections whose paragraphs soft-wrap, so a line's number says little about where it is on screen.
    private static string SectionedBody(int sections) => string.Join(
        "\n\n",
        Enumerable.Range(1, sections).Select(i =>
            $"## Section {i}\n\n{string.Join(' ', Enumerable.Repeat($"words of section {i} that wrap", 12))}\n\nshort line"));

    // The caret is at the start of the given line, and that line is on screen: inside the page's scroll area and, when the
    // textarea scrolls by itself, inside the textarea. A textarea can't be asked where its caret is, so a collapsed clone
    // of it, holding only the text before the caret, says how tall that text is.
    private static async Task ExpectCaretLineInViewAsync(ILocator textarea, string line)
    {
        await Expect(textarea).ToBeFocusedAsync();

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            var caretLine = await textarea.EvaluateAsync<string>("t => t.value.slice(t.selectionStart).split('\\n')[0]");
            var position = await textarea.EvaluateAsync<double[]>(
                """
                t => {
                    const lineHeight = parseFloat(getComputedStyle(t).lineHeight);
                    const clone = t.cloneNode();
                    clone.removeAttribute('aria-label');
                    clone.style.cssText = `position:absolute;visibility:hidden;field-sizing:fixed;height:0;min-height:0;overflow:hidden;width:${t.clientWidth}px`;
                    t.parentElement.append(clone);
                    clone.value = t.value.slice(0, t.selectionStart);
                    const inText = clone.scrollHeight - lineHeight; // the clone's last, empty line is the caret's
                    clone.remove();
                    const inBox = inText - t.scrollTop;
                    const page = t.closest('.jn-page').getBoundingClientRect();
                    return [t.getBoundingClientRect().top + inBox - page.top, page.height, inBox, t.clientHeight, lineHeight];
                }
                """);
            var (inPage, pageHeight, inBox, boxHeight, lineHeight) = (position[0], position[1], position[2], position[3], position[4]);
            if (caretLine == line && inPage >= 0 && inPage + lineHeight <= pageHeight && inBox >= 0 && inBox + lineHeight <= boxHeight)
            {
                return;
            }

            Assert.True(
                DateTime.UtcNow < deadline,
                $"Caret on '{caretLine}', wanted '{line}' on screen: at {inPage:0} of the page's {pageHeight:0}, {inBox:0} of the textarea's {boxHeight:0}.");
            await Task.Delay(100);
        }
    }

    private async Task ShareAsync(Guid noteId, UiUser recipient, NoteSharePermission permission)
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INoteShareRepository>().UpsertAsync(app.Admin.Id, noteId, recipient.Id, permission, DateTimeOffset.UtcNow);
    }
}
