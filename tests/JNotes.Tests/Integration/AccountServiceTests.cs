using JNotes.Core.Data;
using JNotes.Core.Users;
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
    public async Task ChangeMyPasswordAsync_refuses_a_password_shorter_than_the_minimum()
    {
        await CreateAsync("short-pw", UserRole.Member, null, "password123");

        var tooShort = new string('x', PasswordRules.MinLength - 1);
        await Assert.ThrowsAsync<PasswordPolicyException>(() => Account.ChangeMyPasswordAsync("password123", tooShort));

        Assert.NotNull(await Users.VerifyPasswordAsync("short-pw", "password123"));
    }

    [Fact]
    public async Task ChangeMyPasswordAsync_sets_a_password_on_an_oidc_only_account_without_a_current_one()
    {
        await CreateAsync("oidc-only", UserRole.Member, "oidc@example.com", password: null);

        await Account.ChangeMyPasswordAsync(null, "first-password");

        Assert.NotNull(await Users.VerifyPasswordAsync("oidc-only", "first-password"));
    }

    [Fact]
    public async Task ChangeMyPasswordAsync_with_the_right_current_password_replaces_it()
    {
        await CreateAsync("changer", UserRole.Member, null, "password123");

        await Account.ChangeMyPasswordAsync("password123", "a-new-password");

        Assert.NotNull(await Users.VerifyPasswordAsync("changer", "a-new-password"));
        Assert.Null(await Users.VerifyPasswordAsync("changer", "password123"));
    }
}
