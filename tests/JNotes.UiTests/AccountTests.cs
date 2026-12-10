using System.Text.RegularExpressions;
using JNotes.Core.Data;
using JNotes.Core.Users;
using JNotes.Tests.Infrastructure;
using JNotes.UiTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace JNotes.UiTests;

/// <summary>
/// My Account and Change Password run in the browser (WebAssembly) over <c>/api/account</c>. Each test uses a throwaway
/// user created through <see cref="IUserRepository"/> and signs in through the real <c>/login</c> form, because
/// changing a password or a name on the shared <c>admin</c>/<c>bob</c> accounts would break every other test.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class AccountTests(UiAppFixture app, ITestOutputHelper output)
{
    [UiFact]
    public async Task Profile_save_updates_the_name_without_a_reload_and_the_password_change_works_end_to_end()
    {
        var user = await CreateUserAsync();
        const string newPassword = "a-brand-new-password";

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await using var fresh = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            var sockets = new List<string>();
            s.Page.WebSocket += (_, ws) => sockets.Add(ws.Url);

            await SignInAsync(s.Page, user.Username, user.Password);

            // --- My Account: edit the first name; the sidebar picks it up without a reload.
            await s.GotoInteractiveAsync("/account");
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "My Account", Level = 1 })).ToBeVisibleAsync();
            await Expect(s.Page.GetByLabel("Email")).ToBeDisabledAsync(); // a Member can't change their email
            var mark = await Ui.MarkDocumentAsync(s.Page);
            await s.Page.GetByLabel("First name").FillAsync("Carol");
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Save profile" }).ClickAsync();
            await Expect(s.Page.GetByText("Profile saved.")).ToBeVisibleAsync();
            await Expect(Ui.AccountToggle(s.Page)).ToHaveAttributeAsync("title", "Carol");
            await Expect(s.Page.GetByLabel("First name")).ToHaveValueAsync("Carol");
            await Ui.ExpectSameDocumentAsync(s.Page, mark);

            // --- Change Password: wrong current, too short, mismatch, then success.
            s.Allow(@"http 400: POST .*/api/account/password");
            s.Allow(@"console\.error: Failed to load resource: the server responded with a status of 400");
            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Change password" }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/account/change-password$"));
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Change Password", Level = 1 })).ToBeVisibleAsync();

            var current = s.Page.GetByLabel("Current password", new() { Exact = true });
            var next = s.Page.GetByLabel("New password", new() { Exact = true });
            var confirm = s.Page.GetByLabel("Confirm new password", new() { Exact = true });
            var submit = s.Page.GetByRole(AriaRole.Button, new() { Name = "Change password" });

            await current.FillAsync("not the current password");
            await next.FillAsync(newPassword);
            await confirm.FillAsync(newPassword);
            await submit.ClickAsync();
            await Expect(s.Page.GetByText("Current password is incorrect.")).ToBeVisibleAsync();

            await current.FillAsync(user.Password);
            await next.FillAsync("short");
            await confirm.FillAsync("short");
            await submit.ClickAsync();
            await Expect(s.Page.GetByText("New password must be at least 8 characters.")).ToBeVisibleAsync();

            await next.FillAsync(newPassword);
            await confirm.FillAsync(newPassword + "x");
            await submit.ClickAsync();
            await Expect(s.Page.GetByText("New passwords don't match.")).ToBeVisibleAsync();

            await confirm.FillAsync(newPassword);
            await submit.ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/account$"));
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "My Account", Level = 1 })).ToBeVisibleAsync();

            // Nothing opened a circuit: the pages run in the browser.
            Assert.DoesNotContain(sockets, url => url.Contains("/_blazor", StringComparison.Ordinal));

            // --- A fresh browser context signs in with the new password.
            await SignInAsync(fresh.Page, user.Username, newPassword);
            await fresh.GotoInteractiveAsync("/account");
            await Expect(Ui.AccountToggle(fresh.Page)).ToHaveAttributeAsync("title", "Carol");
        }, s, fresh);
    }

    [UiFact]
    public async Task Administration_and_My_account_link_to_each_other_in_the_app()
    {
        await using var s = await UiSession.StartAsync(app, app.Admin, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.GotoInteractiveAsync("/settings");
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Administration", Level = 1 })).ToBeVisibleAsync();

            var mark = await Ui.MarkDocumentAsync(s.Page);

            // Administration -> My account.
            await Ui.AccountToggle(s.Page).ClickAsync();
            await s.Page.GetByRole(AriaRole.Menuitem, new() { Name = "My account", Exact = true }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/account$"));
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "My Account", Level = 1 })).ToBeVisibleAsync();
            await Expect(s.Page.GetByLabel("Email")).ToBeEnabledAsync(); // the admin may edit their own email

            // And back.
            await Ui.AccountToggle(s.Page).ClickAsync();
            await s.Page.GetByRole(AriaRole.Menuitem, new() { Name = "Administration", Exact = true }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/settings$"));
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Administration", Level = 1 })).ToBeVisibleAsync();
            await Ui.ExpectSameDocumentAsync(s.Page, mark);
        }, s);
    }

    [UiFact]
    public async Task An_oidc_only_account_is_asked_to_sign_in_again_before_setting_a_password()
    {
        var user = await CreateOidcOnlyUserAsync();
        var (cookieName, cookieValue) = await TestAuthCookie.ForUserAsync(app.Services, user.Id, DateTimeOffset.UtcNow.AddHours(-1));

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.Context.AddCookiesAsync([new Cookie { Name = cookieName, Value = cookieValue, Url = app.BaseUrl }]);

            await s.GotoInteractiveAsync("/account/change-password");
            await Expect(s.Page.GetByText("For your security, sign in again before setting a password.")).ToBeVisibleAsync();
            var signInAgain = s.Page.GetByRole(AriaRole.Link, new() { Name = "Sign in again" });
            await Expect(signInAgain).ToHaveAttributeAsync("href", "/login/oidc?reauth=true&returnUrl=%2Faccount%2Fchange-password");
            await Expect(s.Page.GetByLabel("New password")).ToHaveCountAsync(0);

            // OIDC is off in the fixture, so the challenge endpoint sends the browser to /login.
            await signInAgain.ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/login$"));
        }, s);
    }

    [UiFact]
    public async Task An_oidc_only_account_that_just_signed_in_sets_its_first_password()
    {
        var user = await CreateOidcOnlyUserAsync();
        const string newPassword = "a-first-password";
        var (cookieName, cookieValue) = await TestAuthCookie.ForUserAsync(app.Services, user.Id, DateTimeOffset.UtcNow);

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await using var fresh = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.Context.AddCookiesAsync([new Cookie { Name = cookieName, Value = cookieValue, Url = app.BaseUrl }]);

            await s.GotoInteractiveAsync("/account/change-password");
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Change Password", Level = 1 })).ToBeVisibleAsync();
            await Expect(s.Page.GetByLabel("Current password", new() { Exact = true })).ToHaveCountAsync(0);
            await s.Page.GetByLabel("New password", new() { Exact = true }).FillAsync(newPassword);
            await s.Page.GetByLabel("Confirm new password", new() { Exact = true }).FillAsync(newPassword);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Change password" }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/account$"));

            await SignInAsync(fresh.Page, user.Username, newPassword);
            await fresh.GotoInteractiveAsync("/account");
            await Expect(fresh.Page.GetByRole(AriaRole.Heading, new() { Name = "My Account", Level = 1 })).ToBeVisibleAsync();
        }, s, fresh);
    }

    private async Task<UiUser> CreateOidcOnlyUserAsync()
    {
        var username = "carol" + Ui.Token();
        await using var scope = app.Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<IUserRepository>()
            .CreateUserAsync(username, UserRole.Member, $"{Guid.NewGuid():N}@example.com", password: null);
        return new UiUser(account.Id, username, "", StorageState: null);
    }

    private async Task<UiUser> CreateUserAsync()
    {
        var username = "carol" + Ui.Token();
        var password = "pw-" + Guid.NewGuid().ToString("N");
        await using var scope = app.Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<IUserRepository>().CreateUserAsync(username, UserRole.Member, null, password);
        return new UiUser(account.Id, username, password, StorageState: null);
    }

    // The real static-SSR /login form, as a person would use it.
    private static async Task SignInAsync(IPage page, string username, string password)
    {
        await page.GotoAsync("/login");
        await page.GetByLabel("Username").FillAsync(username);
        await page.GetByLabel("Password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await page.WaitForURLAsync(url => !url.Contains("/login", StringComparison.Ordinal));
        await Expect(Ui.NewNoteButton(page)).ToBeVisibleAsync();
    }
}
