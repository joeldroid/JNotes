using JNotes.Contracts.Api;
using JNotes.Core.Users;
using JNotes.Web.Auth;

namespace JNotes.Web.Api;

internal static class AccountEndpoints
{
    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/account", async (IAccountService account, CancellationToken cancellationToken) =>
            await account.GetMyAccountAsync(cancellationToken) is { } me
                ? Results.Ok(me)
                : ApiResults.Problem(StatusCodes.Status404NotFound, ApiErrorCodes.AccountNotFound, "Your account no longer exists."));

        api.MapPut("/account/profile", async (UpdateProfileRequest request, IAccountService account, CancellationToken cancellationToken) =>
        {
            try
            {
                await account.UpdateMyProfileAsync(request.FirstName, request.LastName, request.Email, cancellationToken);
                return Results.NoContent();
            }
            catch (InvalidOperationException ex)
            {
                return ApiResults.InvalidOperation(ex);
            }
        });

        api.MapPost("/account/password", async (ChangePasswordRequest request, IAccountService account, IUserRepository users, TimeProvider time, HttpContext context, CancellationToken cancellationToken) =>
        {
            await account.ChangeMyPasswordAsync(request.CurrentPassword, request.NewPassword, cancellationToken);
            // The new password rotated the security stamp, which signs out every session; re-issue this one's cookie.
            await SessionCookie.ReissueAsync(context, users, time, cancellationToken);
            return Results.NoContent();
        });

        api.MapPut("/account/theme", async (SetThemeRequest request, IAccountService account, CancellationToken cancellationToken) =>
        {
            if (!Enum.IsDefined(request.Theme))
            {
                return ApiResults.Validation("Unknown theme.");
            }

            await account.SetMyThemeAsync(request.Theme, cancellationToken);
            return Results.NoContent();
        });

        return api;
    }
}
