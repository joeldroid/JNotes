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
/// Connected agents (<c>/account/agents</c>, WebAssembly, over <c>/api/account/tokens</c>). Each test uses a throwaway
/// <c>carol&lt;token&gt;</c> user, so the shared accounts keep their passwords and token counts. The fixture starts the host with
/// <c>MCP_ENABLED=true</c>; the off state (no routes, no page content) is covered by the API tests, which can start a second host.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class AgentAccessTests(UiAppFixture app, ITestOutputHelper output)
{
    [UiFact]
    public async Task A_token_is_created_shown_once_listed_and_revoked_with_confirmation()
    {
        var user = await CreateUserAsync();
        var name = Ui.Unique("laptop");

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await SignInAsync(s.Page, user.Username, user.Password);

            // --- Reached from My account.
            await s.GotoInteractiveAsync("/account");
            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Connected agents" }).ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/account/agents$"));
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Connected agents", Level = 1 })).ToBeVisibleAsync();
            await Expect(s.Page.GetByText("You have no access tokens.")).ToBeVisibleAsync();
            await Expect(s.Page.GetByLabel("Expires")).ToHaveValueAsync("90"); // the default

            // --- A wrong password is refused with a message and creates nothing.
            s.Allow(@"http 400: POST .*/api/account/tokens");
            s.Allow(@"console\.error: Failed to load resource: the server responded with a status of 400");
            await s.Page.GetByLabel("Name", new() { Exact = true }).FillAsync(name);
            await s.Page.GetByLabel("Current password").FillAsync("not the password");
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Create token" }).ClickAsync();
            await Expect(s.Page.GetByText("Current password is incorrect.")).ToBeVisibleAsync();
            await Expect(s.Page.GetByText("You have no access tokens.")).ToBeVisibleAsync();

            // --- The right one creates it: the secret, a ready-to-paste command and a header value appear, once.
            await s.Page.GetByLabel("Current password").FillAsync(user.Password);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Create token" }).ClickAsync();
            await Expect(s.Page.GetByText($"Token \"{name}\" created.")).ToBeVisibleAsync();

            var secretBox = s.Page.Locator("#new-token-secret");
            await Expect(secretBox).ToHaveTextAsync(new Regex("^jnt_[A-Za-z0-9_-]{43}$"));
            var secret = (await secretBox.TextContentAsync())!;
            var snippet = s.Page.Locator("#new-token-snippet");
            await Expect(snippet).ToContainTextAsync("claude mcp add --transport http jnotes " + app.BaseUrl.TrimEnd('/') + "/mcp --header \"Authorization: Bearer " + secret + "\"");
            await Expect(s.Page.GetByRole(AriaRole.Button, new() { Name = "Copy token" })).ToBeVisibleAsync();
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Copy command" }).ClickAsync(); // a failing clipboard is caught, not an error
            await Expect(s.Page.Locator("#new-token-header")).ToHaveTextAsync("Bearer " + secret);
            await Expect(s.Page.GetByRole(AriaRole.Button, new() { Name = "Copy header value" })).ToHaveAttributeAsync("data-copy-target", "new-token-header");

            // --- It is in the list (without the secret), and the form is ready for the next one.
            var row = s.Page.Locator("tbody tr", new() { HasText = name });
            await Expect(row).ToHaveCountAsync(1);
            await Expect(row).ToContainTextAsync("Read only");
            await Expect(row).ToContainTextAsync("Never"); // last used
            await Expect(row.Locator("td").Nth(4)).Not.ToContainTextAsync("Never"); // expires: the 90-day default
            await Expect(row).Not.ToContainTextAsync(secret);
            await Expect(s.Page.GetByLabel("Name", new() { Exact = true })).ToHaveValueAsync("");

            // --- The secret is gone once the page is left, and was never stored in the browser.
            Assert.DoesNotContain(secret, await s.Page.EvaluateAsync<string>("() => JSON.stringify(localStorage) + JSON.stringify(sessionStorage) + document.cookie"), StringComparison.Ordinal);
            await s.Page.GetByRole(AriaRole.Link, new() { Name = "Back to My account" }).First.ClickAsync();
            await s.Page.WaitForURLAsync(new Regex("/account$"));
            await s.Page.GoBackAsync();
            await Expect(s.Page.GetByRole(AriaRole.Heading, new() { Name = "Connected agents", Level = 1 })).ToBeVisibleAsync();
            await Expect(row).ToHaveCountAsync(1);
            await Expect(s.Page.Locator("#new-token-secret")).ToHaveCountAsync(0);
            Assert.DoesNotContain(secret, await s.Page.ContentAsync(), StringComparison.Ordinal);
            Assert.DoesNotContain(secret, s.Page.Url, StringComparison.Ordinal);

            // --- Revoking asks first; Cancel keeps it, Revoke deletes it.
            await row.GetByRole(AriaRole.Button, new() { Name = "Revoke" }).ClickAsync();
            var dialog = s.Page.Locator("dialog[open]");
            await Expect(dialog).ToContainTextAsync($"Revoke \"{name}\"?");
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
            await Expect(dialog).ToHaveCountAsync(0);
            await Expect(row).ToHaveCountAsync(1);

            await row.GetByRole(AriaRole.Button, new() { Name = "Revoke" }).ClickAsync();
            await dialog.GetByRole(AriaRole.Button, new() { Name = "Revoke", Exact = true }).ClickAsync();
            await Expect(row).ToHaveCountAsync(0);
            await Expect(s.Page.GetByText("You have no access tokens.")).ToBeVisibleAsync();
        }, s);
    }

    [UiFact]
    public async Task A_read_and_write_token_that_never_expires_says_so_in_the_list()
    {
        var user = await CreateUserAsync();
        var name = Ui.Unique("writer");

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await SignInAsync(s.Page, user.Username, user.Password);
            await s.GotoInteractiveAsync("/account/agents");

            await s.Page.GetByLabel("Name", new() { Exact = true }).FillAsync(name);
            await s.Page.GetByLabel("Access").SelectOptionAsync("ReadWrite");
            await s.Page.GetByLabel("Expires").SelectOptionAsync("0");
            await s.Page.GetByLabel("Current password").FillAsync(user.Password);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Create token" }).ClickAsync();

            var row = s.Page.Locator("tbody tr", new() { HasText = name });
            await Expect(row).ToHaveCountAsync(1);
            await Expect(row.Locator("td").Nth(1)).ToHaveTextAsync("Read and write");
            await Expect(row.Locator("td").Nth(4)).ToHaveTextAsync("Never");

            // Dismissing the one-time alert removes the secret.
            await Expect(s.Page.Locator("#new-token-secret")).ToHaveCountAsync(1);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Dismiss" }).ClickAsync();
            await Expect(s.Page.Locator("#new-token-secret")).ToHaveCountAsync(0);
        }, s);
    }

    [UiFact]
    public async Task An_oidc_only_account_is_asked_to_sign_in_again_and_a_fresh_one_creates_a_token_without_a_password()
    {
        var stale = await CreateOidcOnlyUserAsync();
        var fresh = await CreateOidcOnlyUserAsync();
        var (staleName, staleValue) = await TestAuthCookie.ForUserAsync(app.Services, stale.Id, DateTimeOffset.UtcNow.AddHours(-1));
        var (freshName, freshValue) = await TestAuthCookie.ForUserAsync(app.Services, fresh.Id, DateTimeOffset.UtcNow);
        var tokenName = Ui.Unique("oidc");

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await using var f = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: new() { Width = 1280, Height = 800 });
        await UiSession.RunAsync(async () =>
        {
            await s.Context.AddCookiesAsync([new Cookie { Name = staleName, Value = staleValue, Url = app.BaseUrl }]);
            await s.GotoInteractiveAsync("/account/agents");
            await Expect(s.Page.GetByText("For your security, sign in again before creating an access token.")).ToBeVisibleAsync();
            await Expect(s.Page.GetByRole(AriaRole.Link, new() { Name = "Sign in again" }))
                .ToHaveAttributeAsync("href", "/login/oidc?reauth=true&returnUrl=%2Faccount%2Fagents");
            await Expect(s.Page.GetByLabel("Name", new() { Exact = true })).ToHaveCountAsync(0);
            await Expect(s.Page.GetByLabel("Current password")).ToHaveCountAsync(0);

            await f.Context.AddCookiesAsync([new Cookie { Name = freshName, Value = freshValue, Url = app.BaseUrl }]);
            await f.GotoInteractiveAsync("/account/agents");
            await Expect(f.Page.GetByLabel("Current password")).ToHaveCountAsync(0);
            await f.Page.GetByLabel("Name", new() { Exact = true }).FillAsync(tokenName);
            await f.Page.GetByRole(AriaRole.Button, new() { Name = "Create token" }).ClickAsync();
            await Expect(f.Page.GetByText($"Token \"{tokenName}\" created.")).ToBeVisibleAsync();
        }, s, f);
    }

    [UiFact]
    public async Task The_page_does_not_overflow_sideways_on_a_phone()
    {
        var user = await CreateUserAsync();
        var name = new string('w', ApiTokenRules.MaxNameLength); // the longest name, with nowhere to wrap
        var stale = await CreateOidcOnlyUserAsync();
        var (staleName, staleValue) = await TestAuthCookie.ForUserAsync(app.Services, stale.Id, DateTimeOffset.UtcNow.AddHours(-1));
        var phone = new ViewportSize { Width = 390, Height = 844 };

        await using var s = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: phone);
        await using var o = await UiSession.StartAsync(app, Ui.Anonymous, output, viewport: phone);
        await UiSession.RunAsync(async () =>
        {
            await SignInOnPhoneAsync(s.Page, user.Username, user.Password);
            await s.GotoInteractiveAsync("/account/agents");
            await Expect(s.Page.GetByText("You have no access tokens.")).ToBeVisibleAsync();
            await ExpectNoSidewaysScrollAsync(s.Page, "no tokens");

            await s.Page.GetByLabel("Name", new() { Exact = true }).FillAsync(name);
            await s.Page.GetByLabel("Current password").FillAsync(user.Password);
            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Create token" }).ClickAsync();
            await Expect(s.Page.Locator("#new-token-snippet")).ToBeVisibleAsync();
            await Expect(s.Page.Locator("#new-token-header")).ToBeVisibleAsync();
            await Expect(s.Page.Locator("tbody tr")).ToHaveCountAsync(1);
            await ExpectNoSidewaysScrollAsync(s.Page, "the one-time token shown");

            await s.Page.GetByRole(AriaRole.Button, new() { Name = "Dismiss" }).ClickAsync();
            await Expect(s.Page.Locator("#new-token-secret")).ToHaveCountAsync(0);
            await ExpectNoSidewaysScrollAsync(s.Page, "the token list");

            await o.Context.AddCookiesAsync([new Cookie { Name = staleName, Value = staleValue, Url = app.BaseUrl }]);
            await o.GotoInteractiveAsync("/account/agents");
            await Expect(o.Page.GetByRole(AriaRole.Link, new() { Name = "Sign in again" })).ToBeVisibleAsync();
            await ExpectNoSidewaysScrollAsync(o.Page, "sign in again");
        }, s, o);
    }

    // Neither the document nor the page's scroller may be wider than the screen. The token table scrolls inside its own box.
    private static async Task ExpectNoSidewaysScrollAsync(IPage page, string state)
    {
        var report = await page.EvaluateAsync<string>(
            """
            () => {
                const root = document.documentElement;
                const main = document.querySelector('main.jn-page');
                if (root.scrollWidth <= root.clientWidth && main.scrollWidth <= main.clientWidth) return '';
                const offenders = [...document.querySelectorAll('body *')]
                    .filter(e => { const r = e.getBoundingClientRect(); return r.width > 0 && r.right > root.clientWidth + 0.5; })
                    .map(e => `${e.tagName.toLowerCase()}.${[...e.classList].join('.')} right=${Math.round(e.getBoundingClientRect().right)} inTableScroll=${!!e.closest('.jn-table-scroll')}`);
                return `document ${root.scrollWidth}/${root.clientWidth}, main ${main.scrollWidth}/${main.clientWidth}\n${offenders.join('\n')}`;
            }
            """);
        Assert.True(report.Length == 0, $"Sideways scroll with {state}: {report}");
    }

    // Below 900px the ribbon is hidden, so the usual "signed in" sign (its New note link) isn't there.
    private static async Task SignInOnPhoneAsync(IPage page, string username, string password)
    {
        await page.GotoAsync("/login");
        await page.GetByLabel("Username").FillAsync(username);
        await page.GetByLabel("Password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await page.WaitForURLAsync(url => !url.Contains("/login", StringComparison.Ordinal));
        await Expect(page.Locator(".jn-shell")).ToBeVisibleAsync();
    }

    private async Task<UiUser> CreateUserAsync()
    {
        var username = "carol" + Ui.Token();
        var password = "pw-" + Guid.NewGuid().ToString("N");
        await using var scope = app.Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<IUserRepository>().CreateUserAsync(username, UserRole.Member, null, password);
        return new UiUser(account.Id, username, password, StorageState: null);
    }

    private async Task<UiUser> CreateOidcOnlyUserAsync()
    {
        var username = "carol" + Ui.Token();
        await using var scope = app.Services.CreateAsyncScope();
        var account = await scope.ServiceProvider.GetRequiredService<IUserRepository>()
            .CreateUserAsync(username, UserRole.Member, $"{Guid.NewGuid():N}@example.com", password: null);
        return new UiUser(account.Id, username, "", StorageState: null);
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
