using System.Globalization;
using System.Security.Claims;
using JNotes.Core.Data;

namespace JNotes.Core.Users;

/// <summary>
/// Builds the <see cref="ClaimsPrincipal"/> JNotes signs in with — pure <see cref="System.Security.Claims"/>
/// logic (no ASP.NET Core dependency, so this can live in Core). Used identically by the password
/// login handler and OIDC's token-validated handler (both in <c>JNotes.Web</c>), so the resulting
/// claim shape is the same no matter which method was used to sign in — nothing downstream
/// (<c>AuthenticatedCurrentUserContext</c>, <c>[Authorize(Roles = ...)]</c>) needs to care.
/// </summary>
public static class ClaimsPrincipalFactory
{
    public static ClaimsPrincipal Create(UserAccount user, string authenticationType, DateTimeOffset authenticatedAt)
    {
        var identity = new ClaimsIdentity(authenticationType);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Name, user.Username));
        identity.AddClaim(new Claim(ClaimTypes.Role, user.Role.ToString()));
        identity.AddClaim(new Claim(JNotesClaimTypes.SecurityStamp, user.SecurityStamp));
        identity.AddClaim(new Claim(
            JNotesClaimTypes.AuthenticatedAt,
            authenticatedAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
            ClaimValueTypes.Integer64));
        return new ClaimsPrincipal(identity);
    }

    /// <summary>When the principal last actively signed in, or null if the claim is missing or unparsable.</summary>
    public static DateTimeOffset? GetAuthenticatedAt(ClaimsPrincipal principal)
    {
        var value = principal.FindFirst(JNotesClaimTypes.AuthenticatedAt)?.Value;
        return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
    }

    /// <summary>
    /// Whether <paramref name="principal"/> still describes <paramref name="user"/>: same id, same role and the same
    /// security stamp. A missing stamp claim (a cookie from before stamps existed) is not current.
    /// </summary>
    public static bool IsCurrent(ClaimsPrincipal principal, UserAccount? user)
    {
        return user is not null
            && principal.FindFirst(ClaimTypes.NameIdentifier)?.Value == user.Id.ToString()
            && principal.FindFirst(ClaimTypes.Role)?.Value == user.Role.ToString()
            && SecurityStamp.Matches(principal.FindFirst(JNotesClaimTypes.SecurityStamp)?.Value, user.SecurityStamp);
    }
}
