using System.Text.RegularExpressions;
using JNotes.Core.Data;
using JNotes.Core.Users;
using JNotes.UiTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

[Collection(UiCollection.Name)]
public sealed class SignInThrottleTests(UiAppFixture app, ITestOutputHelper output)
{
    [UiFact]
    public async Task Ten_wrong_passwords_then_the_right_one_shows_the_throttle_message()
    {
        // A throwaway user: the shared accounts must keep their sign-in budget.
        var username = "carol" + Ui.Token();
        var password = "pw-" + Guid.NewGuid().ToString("N");
        await using (var scope = app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserRepository>().CreateUserAsync(username, UserRole.Member, null, password);
        }

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output);
        await UiSession.RunAsync(async () =>
        {
            s.Allow(@"http 429: POST .*/login");
            s.Allow(@"console\.error: Failed to load resource: the server responded with a status of 429");

            await s.Page.GotoAsync("/login");
            for (var i = 0; i < 10; i++)
            {
                await SubmitAsync(s.Page, username, "definitely-not-the-password");
                await Expect(s.Page.GetByText("Invalid username or password.")).ToBeVisibleAsync();
            }

            await SubmitAsync(s.Page, username, password);

            await Expect(s.Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Too many failed sign-in attempts. Try again in 15 minutes.");
            await Expect(s.Page.GetByText("Welcome to JNotes")).ToBeVisibleAsync();
            await Expect(s.Page).ToHaveURLAsync(new Regex("/login$"));
        }, s);
    }

    // Each submit is a full page load whose result reads like the previous one, so mark the old document and wait for a new one.
    private static async Task SubmitAsync(IPage page, string username, string password)
    {
        await page.GetByLabel("Username").FillAsync(username);
        await page.GetByLabel("Password").FillAsync(password);
        await page.EvaluateAsync("() => document.body.dataset.submitted = 'true'");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await Expect(page.Locator("body:not([data-submitted]) .auth-card")).ToBeVisibleAsync();
    }
}
