using JNotes.Core.Data;
using JNotes.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JNotes.Tests.Integration;

public class AccountServiceTests : IAsyncLifetime
{
    private CoreServicesFixture _fixture = null!;

    public async Task InitializeAsync() => _fixture = await CoreServicesFixture.CreateAsync();

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private IAccountService Account => _fixture.Account;

    private IUserRepository Users => _fixture.UserRepository;

    private async Task<Guid> CreateAsync(string username, UserRole role, string? email, string? password)
    {
        var user = await Users.CreateUserAsync(username, role, email, password);
        _fixture.ActAs(user.Id);
        return user.Id;
    }

    [Fact]
    public async Task GetMyAccountAsync_maps_display_name_initials_and_flags()
    {
        var id = await CreateAsync("jane", UserRole.Admin, "jane@example.com", "password123");
        await Account.UpdateMyProfileAsync("Jane", "Doe", "jane@example.com");

        var me = await Account.GetMyAccountAsync();

        Assert.NotNull(me);
        Assert.Equal(id, me.Id);
        Assert.Equal("jane", me.Username);
        Assert.Equal("Jane", me.DisplayName);
        Assert.Equal("JD", me.Initials);
        Assert.Equal("jane@example.com", me.Email);
        Assert.True(me.IsAdmin);
        Assert.True(me.HasPassword);
    }

    [Fact]
    public async Task GetMyAccountAsync_falls_back_to_the_username_and_reports_no_password_for_an_oidc_only_account()
    {
        await CreateAsync("oidc-user", UserRole.Member, "o@example.com", password: null);

        var me = await Account.GetMyAccountAsync();

        Assert.NotNull(me);
        Assert.Equal("oidc-user", me.DisplayName);
        Assert.Equal("OI", me.Initials);
        Assert.False(me.IsAdmin);
        Assert.False(me.HasPassword);
    }

    [Fact]
    public async Task GetMyAccountAsync_returns_null_when_the_account_is_gone()
    {
        var id = await CreateAsync("gone", UserRole.Member, null, "password123");
        await Users.DeleteUserAsync(id);

        Assert.Null(await Account.GetMyAccountAsync());
    }

    [Fact]
    public async Task A_member_may_save_their_email_back_unchanged_but_not_change_or_clear_it()
    {
        await CreateAsync("member", UserRole.Member, "member@example.com", "password123");

        await Account.UpdateMyProfileAsync("Mem", null, "member@example.com");
        Assert.Equal("Mem", (await Account.GetMyAccountAsync())!.FirstName);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Account.UpdateMyProfileAsync("Mem", null, "other@example.com"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Account.UpdateMyProfileAsync("Mem", null, null));

        Assert.Equal("member@example.com", (await Account.GetMyAccountAsync())!.Email);
    }

    [Fact]
    public async Task An_admin_can_change_their_own_email()
    {
        await CreateAsync("boss", UserRole.Admin, "boss@example.com", "password123");

        await Account.UpdateMyProfileAsync(null, null, "new-boss@example.com");

        Assert.Equal("new-boss@example.com", (await Account.GetMyAccountAsync())!.Email);
    }

    [Fact]
    public async Task ChangeMyPasswordAsync_refuses_a_wrong_current_password()
    {
        await CreateAsync("pw-user", UserRole.Member, null, "password123");

        await Assert.ThrowsAsync<IncorrectPasswordException>(() => Account.ChangeMyPasswordAsync("wrong-password", "brand-new-password"));
        await Assert.ThrowsAsync<IncorrectPasswordException>(() => Account.ChangeMyPasswordAsync(null, "brand-new-password"));

        Assert.NotNull(await Users.VerifyPasswordAsync("pw-user", "password123"));
    }

    [Fact]
    public async Task ChangeMyPasswordAsync_is_refused_after_ten_wrong_current_passwords_even_with_the_right_one_until_the_window_ends()
    {
        await CreateAsync("guessed", UserRole.Member, null, "password123");
        for (var i = 0; i < 10; i++)
        {
            await Assert.ThrowsAsync<IncorrectPasswordException>(() => Account.ChangeMyPasswordAsync("wrong-password", "brand-new-password"));
        }

        await Assert.ThrowsAsync<TooManyAttemptsException>(() => Account.ChangeMyPasswordAsync("password123", "brand-new-password"));
        Assert.NotNull(await Users.VerifyPasswordAsync("guessed", "password123"));

        _fixture.Clock.Advance(TimeSpan.FromMinutes(15));
        await Account.ChangeMyPasswordAsync("password123", "brand-new-password");
        Assert.NotNull(await Users.VerifyPasswordAsync("guessed", "brand-new-password"));
    }

    [Fact]
    public async Task ChangeMyPasswordAsync_refuses_a_password_shorter_than_the_minimum()
    {
        await CreateAsync("short-pw", UserRole.Member, null, "password123");

        var tooShort = new string('x', PasswordRules.MinLength - 1);
        await Assert.ThrowsAsync<PasswordPolicyException>(() => Account.ChangeMyPasswordAsync("password123", tooShort));

        Assert.NotNull(await Users.VerifyPasswordAsync("short-pw", "password123"));
    }

    [Fact]
    public async Task ChangeMyPasswordAsync_sets_a_password_on_an_oidc_only_account_without_a_current_one_after_a_recent_sign_in()
    {
        await CreateAsync("oidc-only", UserRole.Member, "oidc@example.com", password: null);
        _fixture.SetAuthenticatedAt(_fixture.Clock.GetUtcNow());

        await Account.ChangeMyPasswordAsync(null, "first-password");

        Assert.NotNull(await Users.VerifyPasswordAsync("oidc-only", "first-password"));
    }

    [Fact]
    public async Task ChangeMyPasswordAsync_refuses_an_oidc_only_account_without_a_recent_sign_in()
    {
        await CreateAsync("oidc-stale", UserRole.Member, "stale@example.com", password: null);

        _fixture.SetAuthenticatedAt(null);
        await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => Account.ChangeMyPasswordAsync(null, "first-password"));

        _fixture.SetAuthenticatedAt(_fixture.Clock.GetUtcNow());
        _fixture.Clock.Advance(TimeSpan.FromMinutes(11));
        await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => Account.ChangeMyPasswordAsync(null, "first-password"));

        Assert.False((await Account.GetMyAccountAsync())!.HasPassword);
        Assert.Null(await Users.VerifyPasswordAsync("oidc-stale", "first-password"));
    }

    [Fact]
    public async Task ChangeMyPasswordAsync_ignores_sign_in_age_when_a_password_exists()
    {
        await CreateAsync("old-signin", UserRole.Member, null, "password123");
        _fixture.SetAuthenticatedAt(_fixture.Clock.GetUtcNow().AddDays(-3));

        await Account.ChangeMyPasswordAsync("password123", "a-new-password");

        Assert.NotNull(await Users.VerifyPasswordAsync("old-signin", "a-new-password"));
    }

    [Fact]
    public async Task ChangeMyPasswordAsync_rotates_the_security_stamp()
    {
        var id = await CreateAsync("rotator", UserRole.Member, null, "password123");
        var before = (await Users.GetUserByIdAsync(id))!.SecurityStamp;

        await Account.ChangeMyPasswordAsync("password123", "a-new-password");

        Assert.NotEqual(before, (await Users.GetUserByIdAsync(id))!.SecurityStamp);
    }

    [Fact]
    public async Task GetMyAccountAsync_reports_MustReauthenticateToSetPassword()
    {
        await CreateAsync("must-reauth", UserRole.Member, "m@example.com", password: null);

        _fixture.SetAuthenticatedAt(_fixture.Clock.GetUtcNow().AddHours(-1));
        Assert.True((await Account.GetMyAccountAsync())!.MustReauthenticateToSetPassword);

        _fixture.SetAuthenticatedAt(_fixture.Clock.GetUtcNow());
        Assert.False((await Account.GetMyAccountAsync())!.MustReauthenticateToSetPassword);

        await CreateAsync("has-pw", UserRole.Member, null, "password123");
        _fixture.SetAuthenticatedAt(null);
        Assert.False((await Account.GetMyAccountAsync())!.MustReauthenticateToSetPassword);
    }

    [Fact]
    public async Task ChangeMyPasswordAsync_with_the_right_current_password_replaces_it()
    {
        await CreateAsync("changer", UserRole.Member, null, "password123");

        await Account.ChangeMyPasswordAsync("password123", "a-new-password");

        Assert.NotNull(await Users.VerifyPasswordAsync("changer", "a-new-password"));
        Assert.Null(await Users.VerifyPasswordAsync("changer", "password123"));
    }

    [Fact]
    public async Task The_theme_is_stored_per_user_and_starts_as_System()
    {
        var first = await CreateAsync("theme-one", UserRole.Member, null, "password123");
        Assert.Equal(ThemePreference.System, (await Account.GetMyAccountAsync())!.Theme);
        await Account.SetMyThemeAsync(ThemePreference.Light);
        await Account.SetMyThemeAsync(ThemePreference.Dark);

        await CreateAsync("theme-two", UserRole.Member, null, "password123");
        Assert.Equal(ThemePreference.System, (await Account.GetMyAccountAsync())!.Theme);

        _fixture.ActAs(first);
        Assert.Equal(ThemePreference.Dark, (await Account.GetMyAccountAsync())!.Theme);
    }

    [Fact]
    public async Task SetMyThemeAsync_refuses_an_undefined_value()
    {
        await CreateAsync("theme-bad", UserRole.Member, null, "password123");

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Account.SetMyThemeAsync((ThemePreference)7));
    }

    [Theory]
    [InlineData("Purple")]
    [InlineData("7")]
    [InlineData("")]
    public async Task An_unknown_stored_theme_reads_as_System(string stored)
    {
        var id = await CreateAsync("theme-stored", UserRole.Member, null, "password123");
        var factory = _fixture.Scope.ServiceProvider.GetRequiredService<IDbContextFactory<JNotesDbContext>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.UserSettings.Add(new UserSetting { UserId = id, Key = "ThemePreference", Value = stored });
            // A row left over from the removed dark-mode toggle is ignored.
            db.UserSettings.Add(new UserSetting { UserId = id, Key = "Theme", Value = "Dark" });
            await db.SaveChangesAsync();
        }

        Assert.Equal(ThemePreference.System, (await Account.GetMyAccountAsync())!.Theme);
    }
}
