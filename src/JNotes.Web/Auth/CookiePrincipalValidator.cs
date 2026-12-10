using System.Security.Claims;
using JNotes.Core.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace JNotes.Web.Auth;

/// <summary>
/// The server half of session revalidation. It runs whenever the cookie middleware does, which is on every request,
/// <c>/api</c> calls included, rejecting and signing out a principal for a user who's been deleted, had their role changed
/// or their password changed (the per-account security stamp) since the cookie was issued. A cookie with no stamp claim
/// is rejected too. One <c>Users</c> row read per request: the stamp is a column on that row. Nothing holds a principal
/// beyond a request, so there is no second, timer-based half; the browser answers the resulting 401 by going to <c>/login</c>.
/// </summary>
internal static class CookiePrincipalValidator
{
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var idClaim = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(idClaim, out var userId))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        var userRepository = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
        var user = await userRepository.GetUserByIdAsync(userId, context.HttpContext.RequestAborted);

        if (!ClaimsPrincipalFactory.IsCurrent(context.Principal!, user))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    }
}
