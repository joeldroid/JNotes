using System.Security.Claims;
using JNotes.Core.Data;
using JNotes.Core.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace JNotes.Tests.Infrastructure;

/// <summary>
/// Mints a real auth cookie with the host's own cookie options and data-protection keys, so a test can simulate a
/// session without an IdP (for instance an OIDC sign-in at a chosen <c>auth_time</c>). Test-only; the app is unchanged.
/// Linked into the UI tests as well.
/// </summary>
public static class TestAuthCookie
{
    public static (string Name, string Value) Create(IServiceProvider services, ClaimsPrincipal principal)
    {
        var scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var options = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(scheme);
        var now = DateTimeOffset.UtcNow;
        var ticket = new AuthenticationTicket(
            principal,
            new AuthenticationProperties { IsPersistent = true, IssuedUtc = now, ExpiresUtc = now.AddHours(1) },
            scheme);
        return (options.Cookie.Name!, options.TicketDataFormat.Protect(ticket));
    }

    /// <summary>A cookie for the account exactly as it is now, signed in at <paramref name="authenticatedAt"/>.</summary>
    public static async Task<(string Name, string Value)> ForUserAsync(IServiceProvider services, Guid userId, DateTimeOffset authenticatedAt)
    {
        await using var scope = services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<IUserRepository>().GetUserByIdAsync(userId)
            ?? throw new InvalidOperationException("No such user.");
        return Create(services, ClaimsPrincipalFactory.Create(user, CookieAuthenticationDefaults.AuthenticationScheme, authenticatedAt));
    }

    /// <summary>A cookie in the legacy shape (id, name and role only), as issued before security stamps existed.</summary>
    public static ClaimsPrincipal WithoutStamp(Guid id, string name, string role)
    {
        var identity = new ClaimsIdentity("Cookies");
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Name, name));
        identity.AddClaim(new Claim(ClaimTypes.Role, role));
        return new ClaimsPrincipal(identity);
    }

    /// <summary>A cookie whose stamp no longer matches the account's.</summary>
    public static ClaimsPrincipal WithStamp(UserAccount user, string stamp)
    {
        var identity = new ClaimsIdentity("Cookies");
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Name, user.Username));
        identity.AddClaim(new Claim(ClaimTypes.Role, user.Role.ToString()));
        identity.AddClaim(new Claim(JNotesClaimTypes.SecurityStamp, stamp));
        return new ClaimsPrincipal(identity);
    }
}
