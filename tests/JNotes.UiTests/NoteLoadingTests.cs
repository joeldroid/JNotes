using System.Text.RegularExpressions;
using JNotes.UiTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>The note page while a request is still on its way (held back by the test), and after the page has been left.</summary>
[Collection(UiCollection.Name)]
public sealed class NoteLoadingTests(UiAppFixture app, ITestOutputHelper output)
{
    private static readonly Regex CreateUrl = new("/api/notes$");
    private static readonly Regex SavedNoteUrl = new("/notes/[0-9a-f-]{36}$");

    // Dispatches Ctrl+E at the document and says whether something prevented it (the note page's shortcut does).
    private const string CtrlEPrevented =
        "() => { const e = new KeyboardEvent('keydown', { key: 'e', ctrlKey: true, bubbles: true, cancelable: true }); document.body.dispatchEvent(e); return e.defaultPrevented; }";

    [UiFact]
    public async Task Save_clicked_again_while_the_saved_note_loads_creates_one_note()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            var creates = 0;
            s.Page.Request += (_, request) =>
            {
                if (request.Method == "POST" && CreateUrl.IsMatch(request.Url))
                {
                    Interlocked.Increment(ref creates);
                }
            };
            await s.GotoInteractiveAsync("/notes/new");
            var load = await Ui.HoldRequestsAsync(s.Page, "GET", new Regex("/api/notes/[0-9a-f-]{36}$"));
            var title = Ui.Unique("Once");
            await s.Page.GetByPlaceholder("Untitled note").FillAsync(title);
            var save = s.Page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });
            await save.ClickAsync();
            await s.Page.WaitForURLAsync(SavedNoteUrl);

            // The draft is still on screen. Forced, because a disabled button is what is expected here.
            await save.ClickAsync(new() { Force = true });
            await s.Page.WaitForTimeoutAsync(500);
            Assert.Equal(1, creates);
            await Expect(save).ToBeDisabledAsync();

            load.SetResult();
            await Expect(s.Page.GetByRole(AriaRole.Button, new() { Name = "More actions" })).ToBeVisibleAsync();
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = title, Level = 1 })).ToBeVisibleAsync();
            await Expect(save).ToHaveCountAsync(0);
            Assert.Equal(1, creates);
        }, s);
    }

    [UiFact]
    public async Task New_note_while_the_saved_note_loads_gives_a_draft_that_can_be_saved()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/notes/new");
            var load = await Ui.HoldRequestsAsync(s.Page, "GET", new Regex("/api/notes/[0-9a-f-]{36}$"));
            var title = s.Page.GetByPlaceholder("Untitled note");
            var save = s.Page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });
            await title.FillAsync(Ui.Unique("Earlier"));
            await save.ClickAsync();
            await s.Page.WaitForURLAsync(SavedNoteUrl);
            var firstId = Ui.NoteIdFromUrl(s.Page.Url);

            await Ui.NewNoteButton(s.Page).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/notes/new$"));
            load.SetResult();
            await Expect(title).ToHaveValueAsync("");
            await Expect(save).ToBeEnabledAsync();

            // "Discard" on New note while already on the draft resets it in place; that draft saves too.
            await title.FillAsync("thrown away");
            await Ui.NewNoteButton(s.Page).ClickAsync();
            await Ui.ConfirmDialogAsync(s.Page, "Discard");
            await Expect(title).ToHaveValueAsync("");

            var second = Ui.Unique("Later");
            await title.FillAsync(second);
            await s.Page.GetByLabel("Note body").FillAsync("second body");
            await save.ClickAsync();
            await s.Page.WaitForURLAsync(SavedNoteUrl);
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = second, Level = 1 })).ToBeVisibleAsync();
            var secondId = Ui.NoteIdFromUrl(s.Page.Url);
            Assert.NotEqual(firstId, secondId);
            await app.ReadNoteFileEventuallyAsync(app.Admin, secondId, file => file.Contains("second body", StringComparison.Ordinal));
        }, s);
    }

    [UiFact]
    public async Task Draft_takes_no_typing_while_it_is_being_saved_and_a_failed_save_can_be_retried()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        AllowFailedCreate(s);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/notes/new");
            var creates = await HoldCreatesAsync(s.Page);
            var body = s.Page.GetByLabel("Note body");
            var save = s.Page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });
            await s.Page.GetByPlaceholder("Untitled note").FillAsync(Ui.Unique("Retry"));
            await body.FillAsync("before");

            await save.ClickAsync();
            await Expect(save).ToBeDisabledAsync();
            await TryTypingAsync(s.Page, body);
            await Expect(body).ToHaveValueAsync("before");

            await creates.FinishAsync(0, fail: true);
            await Expect(s.Page.GetByText("Couldn't save note")).ToBeVisibleAsync();
            await Expect(body).ToHaveValueAsync("before");
            await body.FillAsync("before and after");
            await Expect(save).ToBeEnabledAsync();
            await save.ClickAsync();
            await creates.FinishAsync(1, fail: false);

            await s.Page.WaitForURLAsync(SavedNoteUrl);
            await app.ReadNoteFileEventuallyAsync(
                app.Admin, Ui.NoteIdFromUrl(s.Page.Url), file => file.Contains("before and after", StringComparison.Ordinal));
        }, s);
    }

    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_create_outlived_by_its_draft_leaves_the_next_draft_alone(bool createFails)
    {
        var tag = "late" + Ui.Token();

        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        AllowFailedCreate(s);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/notes/new");
            var creates = await HoldCreatesAsync(s.Page);
            var title = s.Page.GetByPlaceholder("Untitled note");
            var body = s.Page.GetByLabel("Note body");
            var save = s.Page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });
            await title.FillAsync(Ui.Unique("Given up"));
            await s.Page.GetByPlaceholder("Add a tag…").FillAsync(tag);
            await s.Page.GetByText($"Add new tag “{tag}”").ClickAsync();
            await save.ClickAsync();

            await Ui.NewNoteButton(s.Page).ClickAsync();
            await Ui.ConfirmDialogAsync(s.Page, "Discard");

            // The fresh draft isn't held up by the old create, and can start one of its own.
            await Expect(title).ToHaveValueAsync("");
            await Expect(save).ToBeEnabledAsync();
            var next = Ui.Unique("Next");
            await title.FillAsync(next);
            await body.FillAsync("next body");
            await save.ClickAsync();
            await Expect(save).ToBeDisabledAsync();

            await creates.FinishAsync(0, createFails);
            await Expect(s.Page).ToHaveURLAsync(new Regex("/notes/new$"));
            await Expect(title).ToHaveValueAsync(next);
            await Expect(save).ToBeDisabledAsync(); // its own create is still running
            await TryTypingAsync(s.Page, body);
            await Expect(body).ToHaveValueAsync("next body");
            await ExpectNoSaveErrorNowAsync(s.Page);
            if (!createFails)
            {
                // The discarded draft's note was created all the same, and the tree shows it.
                await Expect(Ui.Sidebar(s.Page).GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^" + tag) })).ToBeVisibleAsync();
            }

            await creates.FinishAsync(1, fail: false);
            await s.Page.WaitForURLAsync(SavedNoteUrl);
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = next, Level = 1 })).ToBeVisibleAsync();
        }, s);
    }

    [UiTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_create_outlived_by_its_draft_leaves_another_note_alone(bool createFails)
    {
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Chosen"), "chosen body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        AllowFailedCreate(s);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/notes/new");
            var creates = await HoldCreatesAsync(s.Page);
            await s.Page.GetByPlaceholder("Untitled note").FillAsync(Ui.Unique("Given up"));
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();

            await s.Page.EvaluateAsync("path => Blazor.navigateTo(path)", $"/notes/{id}/edit");
            await Ui.ConfirmDialogAsync(s.Page, "Discard");
            var body = s.Page.GetByLabel("Note body");
            await Expect(body).ToHaveValueAsync("chosen body");

            if (createFails)
            {
                // Looked at before any typing: this note's next successful autosave would clear an error again.
                await creates.FinishAsync(0, fail: true);
                await ExpectNoSaveErrorNowAsync(s.Page);
                await body.FillAsync("chosen body, edited");
            }
            else
            {
                // Finished while the typing is still inside its debounce window, then left before anything else could save it.
                await body.FillAsync("chosen body, edited");
                await creates.FinishAsync(0, fail: false);
            }

            await Expect(s.Page).ToHaveURLAsync(new Regex($"/notes/{id}/edit$"));
            await s.Page.EvaluateAsync("() => Blazor.navigateTo('/')");
            await app.ReadNoteFileEventuallyAsync(app.Admin, id, file => file.Contains("chosen body, edited", StringComparison.Ordinal));
        }, s);
    }

    [UiFact]
    public async Task A_create_that_finishes_while_the_next_note_loads_does_not_replace_it()
    {
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Awaited"), "awaited body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/notes/new");
            var creates = await HoldCreatesAsync(s.Page);
            var url = new Regex($"/api/notes/{id}$");
            var load = await Ui.HoldRequestsAsync(s.Page, "GET", url);
            await s.Page.GetByPlaceholder("Untitled note").FillAsync(Ui.Unique("Given up"));
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();

            await s.Page.EvaluateAsync("path => Blazor.navigateTo(path)", $"/notes/{id}");
            await s.Page.RunAndWaitForRequestAsync(
                () => Ui.ConfirmDialogAsync(s.Page, "Discard"), request => url.IsMatch(request.Url));
            await creates.FinishAsync(0, fail: false);
            await Expect(s.Page).ToHaveURLAsync(new Regex($"/notes/{id}$"));

            load.SetResult();
            await Expect(s.Page.Locator(".note-view .markdown-preview")).ToContainTextAsync("awaited body");
            await Expect(s.Page).ToHaveURLAsync(new Regex($"/notes/{id}$"));
        }, s);
    }

    [UiTheory]
    [InlineData("Discard")]
    [InlineData("Keep editing")]
    public async Task A_create_that_finishes_behind_the_discard_question_waits_for_the_answer(string answer)
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/notes/new");
            var creates = await HoldCreatesAsync(s.Page);
            var title = s.Page.GetByPlaceholder("Untitled note");
            var asked = Ui.Unique("Asked");
            await title.FillAsync(asked);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await Ui.NewNoteButton(s.Page).ClickAsync();
            await Expect(s.Page.Locator("dialog[open]")).ToHaveCountAsync(1);

            await creates.FinishAsync(0, fail: false);
            await Expect(s.Page.Locator("dialog[open]")).ToHaveCountAsync(1);
            await Expect(s.Page).ToHaveURLAsync(new Regex("/notes/new$"));

            await Ui.ConfirmDialogAsync(s.Page, answer);
            await Expect(s.Page.Locator("dialog[open]")).ToHaveCountAsync(0);
            if (answer == "Discard")
            {
                await Expect(title).ToHaveValueAsync("");
                await s.Page.WaitForTimeoutAsync(1000);
                await Expect(s.Page).ToHaveURLAsync(new Regex("/notes/new$"));
                await Expect(s.Page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true })).ToBeEnabledAsync();
            }
            else
            {
                await s.Page.WaitForURLAsync(SavedNoteUrl);
                await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = asked, Level = 1 })).ToBeVisibleAsync();
            }
        }, s);
    }

    [UiFact]
    public async Task The_outgoing_note_takes_no_typing_while_the_next_one_loads()
    {
        var idA = await app.SeedNoteAsync(app.Admin, Ui.Unique("Outgoing"), "body of A");
        var idB = await app.SeedNoteAsync(app.Admin, Ui.Unique("Incoming"), "body of B");

        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync($"/notes/{idA}/edit");
            var body = s.Page.GetByLabel("Note body");
            await Expect(body).ToHaveValueAsync("body of A");
            var load = await Ui.HoldRequestsAsync(s.Page, "GET", new Regex($"/api/notes/{idB}$"));

            await s.Page.RunAndWaitForRequestAsync(
                () => s.Page.EvaluateAsync("path => Blazor.navigateTo(path)", $"/notes/{idB}/edit"),
                request => request.Url.EndsWith($"/api/notes/{idB}", StringComparison.Ordinal));
            await TryTypingAsync(s.Page, body);
            await Expect(body).ToHaveValueAsync("body of A");

            load.SetResult();
            await Expect(body).ToHaveValueAsync("body of B");
            await body.FocusAsync();
            await Expect(body).ToBeFocusedAsync();
            await body.PressSequentiallyAsync("typed ");
            await Ui.WaitForAutosaveAsync(s.Page);
            await app.ReadNoteFileEventuallyAsync(app.Admin, idB, file => file.Contains("typed ", StringComparison.Ordinal));
            Assert.DoesNotContain("LOST", await File.ReadAllTextAsync(app.NoteFilePath(app.Admin, idA)));
        }, s);
    }

    [UiFact]
    public async Task Leaving_while_a_note_loads_shows_no_error_and_keeps_the_last_typing()
    {
        var idA = await app.SeedNoteAsync(app.Admin, Ui.Unique("Typed"), "body of A");
        var idB = await app.SeedNoteAsync(app.Admin, Ui.Unique("Slow"), "body of B");

        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            // A page that has only ever been loading.
            await s.GotoInteractiveAsync("/");
            await LeaveWhileLoadingAsync(s.Page, idB);

            // And one reused from another note, with typing still in its debounce window.
            await s.Page.EvaluateAsync("path => Blazor.navigateTo(path)", $"/notes/{idA}/edit");
            var body = s.Page.GetByLabel("Note body");
            await Expect(body).ToHaveValueAsync("body of A");
            await body.FillAsync("body of A, then more");
            await LeaveWhileLoadingAsync(s.Page, idB);
            await app.ReadNoteFileEventuallyAsync(app.Admin, idA, file => file.Contains("then more", StringComparison.Ordinal));

            // Leaving straight after typing still saves.
            await s.Page.EvaluateAsync("path => Blazor.navigateTo(path)", $"/notes/{idA}/edit");
            await Expect(body).ToHaveValueAsync("body of A, then more");
            await body.FillAsync("body of A, then more, and the rest");
            await s.Page.EvaluateAsync("() => Blazor.navigateTo('/')");
            await app.ReadNoteFileEventuallyAsync(app.Admin, idA, file => file.Contains("and the rest", StringComparison.Ordinal));
        }, s);
    }

    [UiFact]
    public async Task Leaving_before_the_editor_script_arrives_shows_no_error()
    {
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Script"), "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            var url = new Regex(@"/js/image-paste[^/]*\.js$");
            var script = await Ui.HoldRequestsAsync(s.Page, "GET", url);
            await s.Page.RunAndWaitForRequestAsync(
                () => s.Page.EvaluateAsync("path => Blazor.navigateTo(path)", $"/notes/{id}"),
                request => url.IsMatch(request.Url));
            await Expect(s.Page.GetByRole(AriaRole.Button, new() { Name = "More actions" })).ToBeVisibleAsync();
            await s.Page.EvaluateAsync("() => Blazor.navigateTo('/')");
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "All notes", Level = 1 })).ToBeVisibleAsync();

            await s.Page.RunAndWaitForResponseAsync(
                () =>
                {
                    script.SetResult();
                    return Task.CompletedTask;
                },
                response => url.IsMatch(response.Url));
            await s.Page.WaitForTimeoutAsync(1000); // the editor's continuation runs after the import
        }, s);
    }

    [UiFact]
    public async Task Ctrl_E_is_free_again_after_leaving_a_note()
    {
        var id = await app.SeedNoteAsync(app.Admin, Ui.Unique("Shortcut"), "body");

        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/");
            Assert.False(await s.Page.EvaluateAsync<bool>(CtrlEPrevented));

            // Twice: each note page attaches its own listeners.
            for (var visit = 0; visit < 2; visit++)
            {
                await s.Page.EvaluateAsync("path => Blazor.navigateTo(path)", $"/notes/{id}");
                await Expect(s.Page.GetByRole(AriaRole.Button, new() { Name = "More actions" })).ToBeVisibleAsync();
                await s.Page.WaitForFunctionAsync(CtrlEPrevented);

                await s.Page.EvaluateAsync("() => Blazor.navigateTo('/')");
                await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "All notes", Level = 1 })).ToBeVisibleAsync();
                await s.Page.WaitForFunctionAsync($"() => !({CtrlEPrevented})()", null, new() { Timeout = 5_000 });
            }
        }, s);
    }

    // Counted once, not with Expect: that would wait for a wrongly shown error to go away again.
    private static async Task ExpectNoSaveErrorNowAsync(IPage page) =>
        Assert.Equal(0, await page.GetByText("Couldn't save note").CountAsync());

    private static void AllowFailedCreate(UiSession s)
    {
        s.Allow(@"http 500: POST .*/api/notes$");
        s.Allow(@"console\.error: Failed to load resource: .*500.*");
    }

    private static async Task<HeldCreates> HoldCreatesAsync(IPage page)
    {
        var held = new HeldCreates(page);
        await page.RouteAsync(CreateUrl, held.HandleAsync);
        return held;
    }

    // Holds each create (POST /api/notes) until the test finishes it, one at a time and in any order.
    private sealed class HeldCreates(IPage page)
    {
        private readonly List<TaskCompletionSource<bool>> _held = [];

        public async Task HandleAsync(IRoute route)
        {
            if (route.Request.Method != "POST")
            {
                await route.FallbackAsync();
                return;
            }

            var finish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_held)
            {
                _held.Add(finish);
            }

            if (await finish.Task)
            {
                await route.FulfillAsync(new() { Status = 500 });
            }
            else
            {
                await route.FallbackAsync();
            }
        }

        /// <summary>Lets the create with this index (in the order sent) go, and waits for the page to have dealt with it.</summary>
        public async Task FinishAsync(int index, bool fail)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (Count <= index)
            {
                Assert.True(DateTime.UtcNow < deadline, $"Create {index} was never sent.");
                await Task.Delay(50);
            }

            await page.RunAndWaitForResponseAsync(
                () =>
                {
                    lock (_held)
                    {
                        _held[index].SetResult(fail);
                    }

                    return Task.CompletedTask;
                },
                response => response.Request.Method == "POST" && CreateUrl.IsMatch(response.Url));
            await page.WaitForTimeoutAsync(300); // the page's continuation runs after the response
        }

        private int Count
        {
            get
            {
                lock (_held)
                {
                    return _held.Count;
                }
            }
        }
    }

    // Navigates to a note whose load is held, away again, then lets the load finish.
    private static async Task LeaveWhileLoadingAsync(IPage page, Guid id)
    {
        var url = new Regex($"/api/notes/{id}$");
        var load = await Ui.HoldRequestsAsync(page, "GET", url);
        await page.RunAndWaitForRequestAsync(
            () => page.EvaluateAsync("path => Blazor.navigateTo(path)", $"/notes/{id}"),
            request => url.IsMatch(request.Url));
        await page.EvaluateAsync("() => Blazor.navigateTo('/')");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "All notes", Level = 1 })).ToBeVisibleAsync();

        await page.RunAndWaitForResponseAsync(
            () =>
            {
                load.SetResult();
                return Task.CompletedTask;
            },
            response => url.IsMatch(response.Url) && response.Request.Method == "GET");
        await page.WaitForTimeoutAsync(1000); // the page's continuation runs after the response
        await Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync();
        await page.UnrouteAsync(url);
    }

    // What a user who reaches for the textarea would do. Not FillAsync, which waits for (or insists on) an editable field.
    private static async Task TryTypingAsync(IPage page, ILocator field)
    {
        await field.FocusAsync();
        await page.Keyboard.TypeAsync("LOST");
    }
}
