using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests.Infrastructure;

/// <summary>Small helpers shared by the tests.</summary>
public static partial class Ui
{
    /// <summary>A session user with no cookie: what a visitor who has not signed in looks like.</summary>
    public static UiUser Anonymous { get; } = new(Guid.Empty, "anonymous", "", StorageState: null);

    /// <summary>"Groceries" -> "Groceries 3f9a1c2e": titles are unique per test because the database is shared by the whole run.</summary>
    public static string Unique(string prefix) => $"{prefix} {Guid.NewGuid().ToString("N")[..8]}";

    /// <summary>The suffix alone, for tags and search tokens.</summary>
    public static string Token() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>Waits for one debounced autosave: "Unsaved changes" (the 800 ms debounce guarantees it is observable), then "All changes saved".</summary>
    public static async Task WaitForAutosaveAsync(IPage page)
    {
        await Expect(page.GetByText("Unsaved changes")).ToBeVisibleAsync();
        await Expect(page.GetByText("All changes saved")).ToBeVisibleAsync();
    }

    public static Guid NoteIdFromUrl(string url)
    {
        var match = NoteIdRegex().Match(url);
        Assert.True(match.Success, $"No note id in URL '{url}'.");
        return Guid.Parse(match.Groups[1].Value);
    }

    /// <summary>Clicks a button of the open modal dialog (a confirmation or any other <c>&lt;dialog&gt;</c>).</summary>
    public static Task ConfirmDialogAsync(IPage page, string buttonName) =>
        page.Locator("dialog[open]").GetByRole(AriaRole.Button, new() { Name = buttonName, Exact = true }).ClickAsync();

    /// <summary>Opens the note page's "More actions" menu.</summary>
    public static Task MoreActionsAsync(IPage page) =>
        page.GetByRole(AriaRole.Button, new() { Name = "More actions" }).ClickAsync();

    /// <summary>An item of the open menu.</summary>
    public static ILocator MenuItem(IPage page, string name) =>
        page.GetByRole(AriaRole.Menuitem, new() { Name = name, Exact = true });

    /// <summary>
    /// Holds back every request with this method and a matching URL until the returned source is completed, so a test can
    /// act on the page while it is still waiting.
    /// </summary>
    public static async Task<TaskCompletionSource> HoldRequestsAsync(IPage page, string method, Regex url)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync(url, async route =>
        {
            if (route.Request.Method == method)
            {
                await release.Task;
            }

            await route.FallbackAsync();
        });
        return release;
    }

    public static Task<string> ListStyleAsync(ILocator element) =>
        element.EvaluateAsync<string>("e => getComputedStyle(e).listStyleType");

    /// <summary>The left sidebar. The ribbon has links with the same names, so a sidebar link is looked up in here.</summary>
    public static ILocator Sidebar(IPage page) => page.Locator(".jn-sidebar");

    /// <summary>The note tab strip above the view header.</summary>
    public static ILocator Tabs(IPage page) => page.Locator(".jn-tabs");

    /// <summary>A tab's link, by its label.</summary>
    public static ILocator Tab(IPage page, string name) =>
        Tabs(page).GetByRole(AriaRole.Link, new() { Name = name, Exact = true });

    /// <summary>The sidebar's New note button (a link to <c>/notes/new</c>).</summary>
    public static ILocator NewNoteButton(IPage page) =>
        page.Locator(".jn-sidebar").GetByRole(AriaRole.Link, new() { Name = "New note", Exact = true });

    [GeneratedRegex("/notes/([0-9a-fA-F-]{36})")]
    private static partial Regex NoteIdRegex();
}
