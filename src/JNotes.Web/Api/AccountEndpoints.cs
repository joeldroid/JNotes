using JNotes.Contracts.Api;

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

        api.MapPost("/account/password", async (ChangePasswordRequest request, IAccountService account, CancellationToken cancellationToken) =>
        {
            await account.ChangeMyPasswordAsync(request.CurrentPassword, request.NewPassword, cancellationToken);
            return Results.NoContent();
        });

        return api;
    }
}
