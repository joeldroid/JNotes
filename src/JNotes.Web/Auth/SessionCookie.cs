using System.Security.Claims;
using JNotes.Core.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace JNotes.Web.Auth;

internal static class SessionCookie
{
    /// <summary>
    /// Issues a fresh auth cookie for the signed-in user, carrying the account's current security stamp. Called after a
    /// password change in the request whose cookie the validator already passed, so the caller stays signed in while
    /// every other session (still holding the old stamp) is rejected. The original sign-in time is carried over, so a
    /// re-issue never refreshes "recently authenticated". Once <c>SignInAsync</c> has run the cookie handler skips its
    /// sliding-expiration rewrite of the old ticket; the antiforgery token stays valid because it is bound to the
    /// <c>NameIdentifier</c>, which doesn't change.
    /// </summary>
    public static async Task ReissueAsync(HttpContext context, IUserRepository users, TimeProvider time, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId))
        {
            return;
        }

        var user = await users.GetUserByIdAsync(userId, cancellationToken);
        if (user is null)
        {
            return;
        }

        var principal = ClaimsPrincipalFactory.Create(
            user,
            CookieAuthenticationDefaults.AuthenticationScheme,
            ClaimsPrincipalFactory.GetAuthenticatedAt(context.User) ?? time.GetUtcNow());
        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties { IsPersistent = true });
    }
}
