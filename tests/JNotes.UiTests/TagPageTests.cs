using System.Text.RegularExpressions;
using JNotes.Core.Sharing;
using JNotes.UiTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>
/// The tag page (<c>/tags</c>) and the links to it from a note: the breadcrumb's folders and Reading's tag chips. Tags are
/// unique per test (a token), because the database is shared by the whole run.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class TagPageTests(UiAppFixture app, ITestOutputHelper output)
{
    private static readonly ViewportSize Wide = new() { Width = 1280, Height = 800 };

    private static ILocator Crumb(IPage page) => page.Locator(".jn-crumb");

    private static ILocator Content(IPage page) => page.Locator("main.jn-page");

    private static ILocator Heading(IPage page) => Content(page).GetByRole(AriaRole.Heading, new() { Level = 1 });

    // A list row is one link whose name is the title, its tags and its time, so the (unique) title is matched as a substring.
    private static ILocator NoteLink(IPage page, string title) =>
        Content(page).GetByRole(AriaRole.Link, new() { Name = title });

    // A folder link in the page's own row ("garden 2": the label, then its count).
    private static ILocator FolderLink(IPage page, string label, int? count = null) =>
        Content(page).Locator("nav.jn-tag-folders").GetByRole(AriaRole.Link, new() { NameRegex = new Regex($"^{Regex.Escape(label)} {(count?.ToString() ?? @"\d+")}$") });

    [UiFact]
    public async Task Breadcrumb_opens_the_tag_page_with_sub_folder_notes()
    {
        var t = Ui.Token();
        var titleA = Ui.Unique("Garden A");
        var titleB = Ui.Unique("Beds B");
        var titleC = Ui.Unique("Home C");
        var titleD = Ui.Unique("Other D");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "a", $"Home{t}/garden");
        await app.SeedNoteAsync(app.Admin, titleB, "b", $"home{t}/garden/beds");
        await app.SeedNoteAsync(app.Admin, titleC, "c", $"home{t}");
        await app.SeedNoteAsync(app.Admin, titleD, "d", $"other{t}");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}");
            await Expect(Crumb(s.Page).GetByRole(AriaRole.Link, new() { Name = $"Home{t}", Exact = true })).ToBeVisibleAsync();
            await Crumb(s.Page).GetByRole(AriaRole.Link, new() { Name = "garden", Exact = true }).ClickAsync();

            await s.Page.WaitForURLAsync(new Regex($@"/tags\?path=Home{t}%2Fgarden$"));
            // The heading uses the tree's merged spelling ("home" is used by two of the three notes).
            await Expect(Heading(s.Page)).ToHaveTextAsync($"home{t} / garden");
            await Expect(NoteLink(s.Page, titleA)).ToBeVisibleAsync();
            await Expect(NoteLink(s.Page, titleB)).ToBeVisibleAsync();
            await Expect(NoteLink(s.Page, titleC)).ToHaveCountAsync(0);
            await Expect(NoteLink(s.Page, titleD)).ToHaveCountAsync(0);
            await Expect(FolderLink(s.Page, "beds", 1)).ToBeVisibleAsync();
            await Expect(s.Page.Locator(".jn-status")).ToContainTextAsync("2 notes");

            // A page that isn't a note shows the page tab and remembers the note's. The tab's label is the URL's spelling,
            // which differs from the heading's merged one by design.
            await Expect(s.Page.Locator(".jn-tab-remembered .jn-tab-label")).ToHaveTextAsync(titleA);
            await Expect(s.Page.Locator(".jn-tab-selected .jn-tab-label")).ToHaveTextAsync($"Home{t} / garden");
        }, s);
    }

    [UiFact]
    public async Task Tag_chip_in_Reading_and_crumb_ancestors_navigate()
    {
        var t = Ui.Token();
        var titleA = Ui.Unique("Garden A");
        var titleB = Ui.Unique("Beds B");
        var titleC = Ui.Unique("Home C");
        var idA = await app.SeedNoteAsync(app.Admin, titleA, "a", $"Home{t}/garden");
        await app.SeedNoteAsync(app.Admin, titleB, "b", $"home{t}/garden/beds");
        await app.SeedNoteAsync(app.Admin, titleC, "c", $"home{t}");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}");
            await s.Page.Locator(".jn-props a.jn-tag").GetByText($"Home{t}/garden", new() { Exact = true }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($@"/tags\?path=Home{t}%2Fgarden$"));
            await Expect(Heading(s.Page)).ToHaveTextAsync($"home{t} / garden");
            await Expect(NoteLink(s.Page, titleA)).ToBeVisibleAsync();

            // An ancestor in the breadcrumb: the folder and everything below it.
            await Crumb(s.Page).GetByRole(AriaRole.Link, new() { Name = $"home{t}", Exact = true }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($@"/tags\?path=home{t}$"));
            await Expect(NoteLink(s.Page, titleA)).ToBeVisibleAsync();
            await Expect(NoteLink(s.Page, titleB)).ToBeVisibleAsync();
            await Expect(NoteLink(s.Page, titleC)).ToBeVisibleAsync();
            await Expect(s.Page.Locator(".jn-status")).ToContainTextAsync("3 notes");

            // The index lists the top-level folders with their counts.
            await Crumb(s.Page).GetByRole(AriaRole.Link, new() { Name = "Tags", Exact = true }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex(@"/tags$"));
            await Expect(Heading(s.Page)).ToHaveTextAsync("Tags");
            await Expect(FolderLink(s.Page, $"home{t}", 3)).ToBeVisibleAsync();

            // Tag to tag changes only the query string; the heading is focused by the page itself.
            await FolderLink(s.Page, $"home{t}", 3).ClickAsync();
            await FolderLink(s.Page, "garden", 2).ClickAsync();
            await FolderLink(s.Page, "beds", 1).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($@"/tags\?path=home{t}%2Fgarden%2Fbeds$"));
            await Expect(NoteLink(s.Page, titleB)).ToBeVisibleAsync();
            await Expect(NoteLink(s.Page, titleA)).ToHaveCountAsync(0);
            await Expect(NoteLink(s.Page, titleC)).ToHaveCountAsync(0);
            await Expect(Heading(s.Page)).ToBeFocusedAsync();
        }, s);
    }

    [UiFact]
    public async Task Untagged_page_lists_notes_without_tags()
    {
        var title = Ui.Unique("No tags");
        await app.SeedNoteAsync(app.Admin, title, "nothing to file");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/tags");
            await s.Page.GetByRole(AriaRole.Link, new() { NameRegex = new Regex(@"notes? without a tag$") }).ClickAsync();

            await s.Page.WaitForURLAsync(new Regex(@"/tags\?untagged=true$"));
            await Expect(Heading(s.Page)).ToHaveTextAsync("Notes without a tag");
            await Expect(NoteLink(s.Page, title)).ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task Unknown_tag_shows_the_empty_state()
    {
        var t = Ui.Token();

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/tags?path=nope{t}");

            await Expect(Heading(s.Page)).ToHaveTextAsync($"nope{t}");
            await Expect(Content(s.Page).GetByText($"No notes are tagged “nope{t}”.")).ToBeVisibleAsync();
            await Expect(Content(s.Page).GetByRole(AriaRole.Link, new() { Name = "All tags", Exact = true })).ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task Special_characters_round_trip()
    {
        var t = Ui.Token();
        var title = Ui.Unique("Odd tag");
        const string Odd = "a?b#c 50%&+";
        var id = await app.SeedNoteAsync(app.Admin, title, "odd", $"q{t}/{Odd}");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}");
            await Crumb(s.Page).GetByRole(AriaRole.Link, new() { Name = Odd, Exact = true }).ClickAsync();

            await Expect(Heading(s.Page)).ToHaveTextAsync($"q{t} / {Odd}");
            await Expect(NoteLink(s.Page, title)).ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task Dot_segments_stay_literal_in_the_tag_url()
    {
        var t = Ui.Token();
        var title = Ui.Unique("Dots");
        var id = await app.SeedNoteAsync(app.Admin, title, "dots", $"dots{t}/../x");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}");
            await Crumb(s.Page).GetByRole(AriaRole.Link, new() { Name = "..", Exact = true }).ClickAsync();

            await s.Page.WaitForURLAsync(new Regex($@"/tags\?path=dots{t}%2F\.\.$"));
            await Expect(Heading(s.Page)).ToHaveTextAsync($"dots{t} / ..");
            await Expect(NoteLink(s.Page, title)).ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task An_unparseable_untagged_value_is_ignored_not_fatal()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/tags?untagged=1");

            await Expect(Heading(s.Page)).ToHaveTextAsync("Tags");
            await Expect(s.Page.Locator("#blazor-error-ui")).Not.ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task Recipient_sees_a_shared_note_under_the_owners_tag()
    {
        var t = Ui.Token();
        var title = Ui.Unique("Shared tagged");
        var id = await app.SeedNoteAsync(app.Admin, title, "for bob", $"s{t}/x");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<INoteShareRepository>()
                .UpsertAsync(app.Admin.Id, id, app.Bob.Id, NoteSharePermission.Read, DateTimeOffset.UtcNow);
        }

        await using var bob = await UiSession.StartAsync(app, app.Bob, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await bob.GotoInteractiveAsync($"/tags?path=s{t}");
            await Expect(NoteLink(bob.Page, title)).ToBeVisibleAsync();
            await Expect(Content(bob.Page).Locator(".jn-share-chip")).ToContainTextAsync("Shared by admin");

            await NoteLink(bob.Page, title).ClickAsync();
            await bob.Page.WaitForURLAsync(new Regex($"/notes/{id}$"));
            await Crumb(bob.Page).GetByRole(AriaRole.Link, new() { Name = $"s{t}", Exact = true }).ClickAsync();
            await bob.Page.WaitForURLAsync(new Regex($@"/tags\?path=s{t}$"));
            await Expect(NoteLink(bob.Page, title)).ToBeVisibleAsync();
        }, bob);
    }

    [UiFact]
    public async Task Leaving_an_edited_note_through_the_breadcrumb_keeps_the_typing()
    {
        var t = Ui.Token();
        var title = Ui.Unique("Typing A");
        var id = await app.SeedNoteAsync(app.Admin, title, "original body", $"edit{t}/sub");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}/edit");
            var body = s.Page.GetByLabel("Note body");
            await Expect(body).ToHaveValueAsync("original body");

            // No wait for "All changes saved": the navigation itself must flush the pending edit.
            var marker = "typed " + Ui.Token();
            await body.FillAsync("original body\n\n" + marker);
            await Crumb(s.Page).GetByRole(AriaRole.Link, new() { Name = $"edit{t}", Exact = true }).ClickAsync();

            await s.Page.WaitForURLAsync(new Regex($@"/tags\?path=edit{t}$"));
            await app.ReadNoteFileEventuallyAsync(app.Admin, id, file => file.Contains(marker, StringComparison.Ordinal));
        }, s);
    }

    [UiFact]
    public async Task A_draft_has_no_tag_links()
    {
        var tag = "draft" + Ui.Token();

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: Wide);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/notes/new");
            await s.Page.GetByPlaceholder("Add a tag…").FillAsync(tag);
            await s.Page.GetByText($"Add new tag “{tag}”").ClickAsync();

            await s.Page.Keyboard.PressAsync("Control+e");
            // In Source the chips are TagInput's own plain spans, so first prove the page is in Reading, whose chips are
            // the ones that become links for a saved note.
            await Expect(s.Page.Locator("h1.jn-note-title")).ToBeVisibleAsync();
            await Expect(s.Page.Locator(".jn-tag-input")).ToHaveCountAsync(0);
            await Expect(s.Page.Locator(".jn-props .jn-tags > span.jn-tag")).ToHaveCountAsync(1);
            await Expect(s.Page.Locator(".jn-props a.jn-tag")).ToHaveCountAsync(0);
            await Expect(Crumb(s.Page)).ToHaveTextAsync("New note");
            await Expect(Crumb(s.Page).GetByRole(AriaRole.Link)).ToHaveCountAsync(0);

            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Discard", Exact = true }).ClickAsync();
            await Ui.ConfirmDialogAsync(s.Page, "Discard");
            await s.Page.WaitForURLAsync(new Regex(@"^[^?#]*/$"));
        }, s);
    }

    [UiFact]
    public async Task Narrow_screen_crumb_link_closes_overlays()
    {
        var t = Ui.Token();
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Narrow"), "# One\n\nbody", $"narrow{t}");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 800, Height = 900 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{id}");
            var shell = s.Page.Locator(".jn-shell");
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Toggle right sidebar" }).ClickAsync();
            await Expect(shell).ToHaveClassAsync(new Regex("jn-m-right"));

            // The scrim covers the header, so a pointer can't reach the link; the keyboard can (the page behind isn't inert).
            var link = Crumb(s.Page).GetByRole(AriaRole.Link, new() { Name = $"narrow{t}", Exact = true });
            await link.FocusAsync();
            await link.PressAsync("Enter");

            await s.Page.WaitForURLAsync(new Regex($@"/tags\?path=narrow{t}$"));
            await Expect(Heading(s.Page)).ToHaveTextAsync($"narrow{t}");
            await Expect(shell).Not.ToHaveClassAsync(new Regex("jn-m-right"));
        }, s);
    }
}
