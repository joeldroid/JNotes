using JNotes.Contracts.Api;
using JNotes.Core.Agents;
using JNotes.Core.Users;
using JNotes.Web.Auth;
using Microsoft.Extensions.Options;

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

        // Personal access tokens for the MCP endpoint. Unmapped (404) unless MCP_ENABLED, like the PDF route without Gotenberg.
        // Cookie-authenticated and antiforgery-protected like everything here; a token itself never reaches /api.
        if (api.ServiceProvider.GetRequiredService<IOptions<McpOptions>>().Value.Enabled)
        {
            api.MapGet("/account/tokens", async (IApiTokenService tokens, CancellationToken cancellationToken) =>
                Results.Ok(await tokens.ListAsync(cancellationToken)));

            api.MapPost("/account/tokens", async (CreateApiTokenRequest request, IApiTokenService tokens, CancellationToken cancellationToken) =>
                Results.Ok(await tokens.CreateAsync(request.Name, request.Scope, request.ExpiresInDays, request.CurrentPassword, cancellationToken)));

            api.MapDelete("/account/tokens/{id:guid}", async (Guid id, IApiTokenService tokens, CancellationToken cancellationToken) =>
                await tokens.RevokeAsync(id, cancellationToken)
                    ? Results.NoContent()
                    : ApiResults.Problem(StatusCodes.Status404NotFound, ApiErrorCodes.TokenNotFound, "That access token doesn't exist."));
        }

        return api;
    }
}
