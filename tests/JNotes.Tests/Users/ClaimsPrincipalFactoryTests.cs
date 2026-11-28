using System.Security.Claims;
using JNotes.Core.Data;
using JNotes.Core.Users;

namespace JNotes.Tests.Users;

public class ClaimsPrincipalFactoryTests
{
    private static readonly DateTimeOffset SignedInAt = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    private static UserAccount NewUser(UserRole role = UserRole.Member) => new()
    {
        Id = Guid.NewGuid(),
        Username = "alice",
        CreatedAt = DateTimeOffset.UtcNow,
        Role = role,
        SecurityStamp = SecurityStamp.New(),
    };

    [Fact]
    public void Create_adds_the_security_stamp_and_authenticated_at_claims()
    {
        var user = NewUser();

        var principal = ClaimsPrincipalFactory.Create(user, "Cookies", SignedInAt);

        Assert.Equal(user.SecurityStamp, principal.FindFirst(JNotesClaimTypes.SecurityStamp)?.Value);
        Assert.Equal(SignedInAt.ToUnixTimeSeconds().ToString(), principal.FindFirst(JNotesClaimTypes.AuthenticatedAt)?.Value);
        Assert.Equal(user.Id.ToString(), principal.FindFirst(ClaimTypes.NameIdentifier)?.Value);
    }

    [Fact]
    public void GetAuthenticatedAt_round_trips_and_is_null_without_the_claim()
    {
        var principal = ClaimsPrincipalFactory.Create(NewUser(), "Cookies", SignedInAt);

        Assert.Equal(SignedInAt, ClaimsPrincipalFactory.GetAuthenticatedAt(principal));
        Assert.Null(ClaimsPrincipalFactory.GetAuthenticatedAt(new ClaimsPrincipal(new ClaimsIdentity())));
    }

    [Fact]
    public void IsCurrent_accepts_a_principal_for_the_same_user_role_and_stamp()
    {
        var user = NewUser();
        Assert.True(ClaimsPrincipalFactory.IsCurrent(ClaimsPrincipalFactory.Create(user, "Cookies", SignedInAt), user));
    }

    [Fact]
    public void IsCurrent_rejects_a_missing_user() =>
        Assert.False(ClaimsPrincipalFactory.IsCurrent(ClaimsPrincipalFactory.Create(NewUser(), "Cookies", SignedInAt), null));

    [Fact]
    public void IsCurrent_rejects_a_principal_without_a_stamp()
    {
        var user = NewUser();
        var identity = new ClaimsIdentity("Cookies");
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Role, user.Role.ToString()));

        Assert.False(ClaimsPrincipalFactory.IsCurrent(new ClaimsPrincipal(identity), user));
    }

    [Fact]
    public void IsCurrent_rejects_a_stale_stamp()
    {
        var user = NewUser();
        var principal = ClaimsPrincipalFactory.Create(user, "Cookies", SignedInAt);

        user.SecurityStamp = SecurityStamp.New();

        Assert.False(ClaimsPrincipalFactory.IsCurrent(principal, user));
    }

    [Fact]
    public void IsCurrent_rejects_a_changed_role()
    {
        var user = NewUser(UserRole.Member);
        var principal = ClaimsPrincipalFactory.Create(user, "Cookies", SignedInAt);

        user.Role = UserRole.Admin;

        Assert.False(ClaimsPrincipalFactory.IsCurrent(principal, user));
    }
}
