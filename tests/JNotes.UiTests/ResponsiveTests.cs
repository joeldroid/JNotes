using System.Text.RegularExpressions;
using JNotes.UiTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

[Collection(UiCollection.Name)]
public sealed class ResponsiveTests(UiAppFixture app, ITestOutputHelper output)
{
    [UiFact]
    public async Task Sidebar_closes_after_New_note_on_a_narrow_viewport()
    {
        // Below 900 px the sidebar is an overlay, opened from the bar at the top.
        await using var s = await UiSession.StartAsync(app, app.Admin, output, new ViewportSize { Width = 800, Height = 1000 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            var drawer = s.Page.Locator(".jn-sidebar");
            if (!await drawer.IsVisibleAsync())
            {
                await s.Page.GetByRole(AriaRole.Button, new() { Name = "Open sidebar" }).ClickAsync();
            }

            await Expect(drawer).ToBeVisibleAsync();

            await Ui.NewNoteButton(s.Page).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/notes/new$"));
            await Expect(drawer).ToBeHiddenAsync();
        }, s);
    }
}
