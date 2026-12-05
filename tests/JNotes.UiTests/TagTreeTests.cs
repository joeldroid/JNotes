using System.Text.RegularExpressions;
using JNotes.UiTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>The sidebar's tag tree. Tags are unique per test, because the database is shared by the whole run.</summary>
[Collection(UiCollection.Name)]
public sealed class TagTreeTests(UiAppFixture app, ITestOutputHelper output)
{
    [UiFact]
    public async Task Nested_tags_build_folders_and_open_the_note()
    {
        var token = Ui.Token();
        var title = Ui.Unique("Nested");
        var id = await app.SeedNoteAsync(app.Admin, title, "body", $"proj{token}/alpha", $"Proj{token}/beta");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            var sidebar = Ui.Sidebar(s.Page);

            // One folder, although the two tags spell it differently.
            var project = sidebar.GetByRole(AriaRole.Button, new() { NameRegex = new Regex($"^proj{token}", RegexOptions.IgnoreCase) });
            await Expect(project).ToHaveCountAsync(1);
            await Expect(project).ToHaveAttributeAsync("aria-expanded", "false");
            await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = title })).ToHaveCountAsync(0);
            await project.ClickAsync();
            await Expect(project).ToHaveAttributeAsync("aria-expanded", "true");

            var inside = sidebar.GetByRole(AriaRole.Group, new() { Name = $"proj{token}" });
            await Expect(inside.GetByRole(AriaRole.Button, new() { Name = "beta" })).ToHaveCountAsync(1);
            await inside.GetByRole(AriaRole.Button, new() { Name = "alpha" }).ClickAsync();
            await inside.GetByRole(AriaRole.Link, new() { Name = title }).ClickAsync();

            await s.Page.WaitForURLAsync(new Regex($"/notes/{id}$"));
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = title, Level = 1 })).ToBeVisibleAsync();

            await sidebar.GetByRole(AriaRole.Button, new() { Name = "Collapse all" }).ClickAsync();
            await Expect(project).ToHaveAttributeAsync("aria-expanded", "false");
            await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = title })).ToHaveCountAsync(0);
        }, s);
    }

    [UiFact]
    public async Task A_new_note_appears_in_the_tree_after_save()
    {
        var tag = "t-" + Ui.Token();
        var title = Ui.Unique("Fresh");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/notes/new");
            var sidebar = Ui.Sidebar(s.Page);
            var folder = sidebar.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^" + tag) });
            await Expect(folder).ToHaveCountAsync(0);

            await s.Page.GetByPlaceholder("Untitled note").FillAsync(title);
            await s.Page.GetByPlaceholder("Add a tag…").FillAsync(tag);
            await s.Page.GetByText($"Add new tag “{tag}”").ClickAsync();
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/notes/[0-9a-f-]{36}$"));

            // No reload, and sooner than the tree's own staleness bound.
            await folder.ClickAsync();
            await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = title })).ToBeVisibleAsync();

            // Retagging an existing note moves it, once the title/tags autosave has run.
            var moved = "m-" + Ui.Token();
            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Edit", Exact = true }).ClickAsync();
            await s.Page.GetByPlaceholder("Add a tag…").FillAsync(moved);
            await s.Page.GetByText($"Add new tag “{moved}”").ClickAsync();
            await Expect(sidebar.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^" + moved) })).ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task Untagged_holds_notes_without_tags()
    {
        var title = Ui.Unique("Loose");
        var id = await app.SeedNoteAsync(app.Admin, title, "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            var sidebar = Ui.Sidebar(s.Page);
            await sidebar.GetByRole(AriaRole.Button, new() { Name = "Untagged" }).ClickAsync();
            await sidebar.GetByRole(AriaRole.Group, new() { Name = "Untagged" }).GetByRole(AriaRole.Link, new() { Name = title }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex($"/notes/{id}$"));
        }, s);
    }
}
