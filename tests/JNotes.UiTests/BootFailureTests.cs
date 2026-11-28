using JNotes.UiTests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>
/// The WebAssembly host loads <c>GET /api/session</c> before it starts. When that fails (after its bounded retries) the
/// "Loading JNotes…" placeholder must become a message with a Retry button instead of hanging forever. The fault is
/// injected with Playwright's network fulfilment; nothing in the app is mocked.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class BootFailureTests(UiAppFixture app, ITestOutputHelper output)
{
    [UiFact]
    public async Task A_failing_session_load_shows_a_retry_message_and_Retry_loads_the_app()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output);
        await UiSession.RunAsync(async () =>
        {
            s.Allow(@"http 503: GET .*/api/session");
            s.Allow(@"console\.error: Failed to load resource: the server responded with a status of 503.*");

            await s.Page.RouteAsync("**/api/session", route => route.FulfillAsync(new() { Status = 503, ContentType = "text/plain", Body = "unavailable" }));
            await s.Page.GotoAsync("/");

            await Expect(s.Page.GetByText("JNotes couldn't reach the server.")).ToBeVisibleAsync(new() { Timeout = 30_000 });
            var retry = s.Page.GetByRole(AriaRole.Button, new() { Name = "Retry" });
            await Expect(retry).ToBeVisibleAsync();
            await Expect(s.Page.Locator(".mud-layout")).ToHaveCountAsync(0);

            await s.Page.UnrouteAsync("**/api/session");
            await retry.ClickAsync();

            await s.Page.Locator(".mud-layout").WaitForAsync(new() { Timeout = 30_000 });
            await Expect(Ui.NewNoteButton(s.Page)).ToBeVisibleAsync();
        }, s);
    }
}
