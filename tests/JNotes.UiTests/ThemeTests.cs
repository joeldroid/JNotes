using System.Text.RegularExpressions;
using JNotes.Core.Data;
using JNotes.Core.Settings;
using JNotes.Core.Users;
using JNotes.UiTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>
/// The colour theme: it follows the operating system until the user chooses, and the choice is stored on the server.
/// Each signed-in test uses a throwaway user, so <c>admin</c> and <c>bob</c> stay on "Match system".
/// </summary>
[Collection(UiCollection.Name)]
public sealed class ThemeTests(UiAppFixture app, ITestOutputHelper output)
{
    [UiFact]
    public async Task System_follows_the_OS_then_the_ribbon_choice_persists()
    {
        var user = await CreateUserAsync(UserRole.Member);

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
            await SignInAsync(s.Page, user);
            var html = s.Page.Locator("html");
            await Expect(html).ToHaveAttributeAsync("data-theme", "light");
            await Expect(html).ToHaveAttributeAsync("data-theme-pref", "system");

            // Following the system, also live.
            await s.Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
            await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
            await s.Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
            await Expect(html).ToHaveAttributeAsync("data-theme", "light");

            var toggle = s.Page.Locator(".jn-ribbon").GetByRole(AriaRole.Button, new() { Name = "Switch theme" });
            await Expect(toggle).ToHaveAttributeAsync("title", "Switch to dark theme");
            await s.Page.RunAndWaitForResponseAsync(
                () => toggle.ClickAsync(),
                r => r.Url.EndsWith("/api/account/theme", StringComparison.Ordinal) && r.Request.Method == "PUT");
            await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
            await Expect(toggle).ToHaveAttributeAsync("title", "Switch to light theme");
            await Expect(toggle).ToBeFocusedAsync();

            // No flash: the choice is already applied when the document is parsed, long before the app has started.
            var response = await s.Page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var atParse = await s.Page.EvaluateAsync<string>(
                "() => document.documentElement.dataset.theme + ' ' + !!document.querySelector('.jn-shell')");
            Assert.Equal("dark false", atParse);
            Assert.Contains("data-theme-pref=\"dark\"", await response!.TextAsync());

            await s.GotoInteractiveAsync("/account");
            await Expect(s.Page.GetByRole(AriaRole.Radio, new() { Name = "Dark" })).ToBeCheckedAsync();

            // The ribbon button and the radios stay in step on the same page.
            await s.Page.RunAndWaitForResponseAsync(
                () => toggle.ClickAsync(),
                r => r.Url.EndsWith("/api/account/theme", StringComparison.Ordinal));
            await Expect(s.Page.GetByRole(AriaRole.Radio, new() { Name = "Light" })).ToBeCheckedAsync();

            // "Match system" hands it back to the operating system.
            await s.Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
            await Expect(html).ToHaveAttributeAsync("data-theme", "light");
            await s.Page.RunAndWaitForResponseAsync(
                () => s.Page.GetByRole(AriaRole.Radio, new() { Name = "Match system" }).CheckAsync(),
                r => r.Url.EndsWith("/api/account/theme", StringComparison.Ordinal));
            await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
            await Expect(toggle).ToHaveAttributeAsync("title", "Switch to light theme");
            Assert.Equal(ThemePreference.System, await StoredThemeAsync(user));
        }, s);
    }

    [UiFact]
    public async Task Login_page_follows_the_OS()
    {
        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output);
        await UiSession.RunAsync(async () =>
        {
            await s.Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
            await s.Page.GotoAsync("/login");
            var html = s.Page.Locator("html");
            await Expect(html).ToHaveAttributeAsync("data-theme", "dark");

            await s.Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
            await Expect(html).ToHaveAttributeAsync("data-theme", "light");

            await s.Page.ReloadAsync();
            await Expect(html).ToHaveAttributeAsync("data-theme", "light");

            // An enhanced navigation patches <html> back to the server's rendering, which can't know the OS setting.
            await s.Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await s.Page.RunAndWaitForResponseAsync(
                () => s.Page.EvaluateAsync("() => Blazor.navigateTo('/login?again')"),
                r => r.Url.EndsWith("/login?again", StringComparison.Ordinal));
            await s.Page.WaitForTimeoutAsync(500);
            await Expect(html).ToHaveAttributeAsync("data-theme", "light");
        }, s);
    }

    [UiFact]
    public async Task Admin_theme_toggle_works_in_the_circuit()
    {
        var admin = await CreateUserAsync(UserRole.Admin);

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
            await SignInAsync(s.Page, admin);
            await s.GotoInteractiveAsync("/settings");
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Administration", Level = 1 })).ToBeVisibleAsync();

            var toggle = s.Page.Locator(".jn-ribbon").GetByRole(AriaRole.Button, new() { Name = "Switch theme" });
            await Expect(toggle).ToHaveAttributeAsync("title", "Switch to light theme");
            await toggle.ClickAsync();

            await Expect(s.Page.Locator("html")).ToHaveAttributeAsync("data-theme", "light");
            await Expect(toggle).ToHaveAttributeAsync("title", "Switch to dark theme");
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (await StoredThemeAsync(admin) != ThemePreference.Light && DateTime.UtcNow < deadline)
            {
                await Task.Delay(100);
            }

            Assert.Equal(ThemePreference.Light, await StoredThemeAsync(admin));
        }, s);
    }

    private async Task<ThemePreference> StoredThemeAsync(UiUser user)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISettingsService>().GetUserThemeAsync(user.Id);
    }

    private async Task<UiUser> CreateUserAsync(UserRole role)
    {
        var username = "theme" + Ui.Token();
        var password = "pw-" + Guid.NewGuid().ToString("N");
        await using var scope = app.Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<IUserRepository>().CreateUserAsync(username, role, null, password);
        return new UiUser(account.Id, username, password, StorageState: null);
    }

    private static async Task SignInAsync(IPage page, UiUser user)
    {
        await page.GotoAsync("/login");
        await page.GetByLabel("Username").FillAsync(user.Username);
        await page.GetByLabel("Password").FillAsync(user.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await page.WaitForURLAsync(new Regex("^[^?#]*/$"));
        await Expect(Ui.NewNoteButton(page)).ToBeVisibleAsync();
    }
}
