using JNotes.Contracts.Api;
using JNotes.Web.Auth;

namespace JNotes.Web.Api;

/// <summary>
/// Admin-only: the AdminOnly policy here, and AdministrationService re-checks the live role in Core. The group nests inside
/// <c>/api</c>, so authentication, the exception filter and the antiforgery filter apply too. Never log a request body:
/// several carry a username, an email or a password.
/// </summary>
internal static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder api)
    {
        var admin = api.MapGroup("/admin").RequireAuthorization(AuthPolicies.AdminOnly);

        admin.MapGet("/overview", async (IAdministrationService administration, CancellationToken cancellationToken) =>
            Results.Ok(await administration.GetOverviewAsync(cancellationToken)));

        admin.MapPut("/security/password-auth", async (SetPasswordAuthRequest request, IAdministrationService administration, CancellationToken cancellationToken) =>
        {
            try
            {
                await administration.SetPasswordAuthEnabledAsync(request.Enabled, cancellationToken);
                return Results.NoContent();
            }
            catch (InvalidOperationException ex)
            {
                return ApiResults.InvalidOperation(ex);
            }
        });

        admin.MapPost("/index/rescan", async (IAdministrationService administration, CancellationToken cancellationToken) =>
            Results.Ok(await administration.RescanMyNotesAsync(cancellationToken)));

        admin.MapPut("/images/cleanup-interval", async (SetImageCleanupIntervalRequest request, IAdministrationService administration, CancellationToken cancellationToken) =>
        {
            await administration.SetImageCleanupIntervalDaysAsync(request.Days, cancellationToken);
            return Results.NoContent();
        });

        admin.MapPost("/images/cleanup", async (IAdministrationService administration, CancellationToken cancellationToken) =>
            Results.Ok(await administration.CleanUpImagesNowAsync(cancellationToken)));

        admin.MapGet("/users", async (IAdministrationService administration, CancellationToken cancellationToken) =>
            Results.Ok(await administration.ListUsersAsync(cancellationToken)));

        admin.MapPost("/users", async (CreateUserRequest request, IAdministrationService administration, CancellationToken cancellationToken) =>
            Results.Ok(await administration.CreateUserAsync(request.Username, request.IsAdmin, request.Email, request.Password, cancellationToken)));

        admin.MapPut("/users/{id:guid}/profile", async (Guid id, UpdateProfileRequest request, IAdministrationService administration, CancellationToken cancellationToken) =>
        {
            try
            {
                await administration.UpdateUserProfileAsync(id, request.FirstName, request.LastName, request.Email, cancellationToken);
                return Results.NoContent();
            }
            catch (InvalidOperationException ex)
            {
                return ApiResults.InvalidOperation(ex);
            }
        });

        admin.MapPost("/users/{id:guid}/password", async (Guid id, ResetPasswordRequest request, IAdministrationService administration, CancellationToken cancellationToken) =>
        {
            try
            {
                await administration.ResetUserPasswordAsync(id, request.NewPassword, cancellationToken);
                return Results.NoContent();
            }
            catch (InvalidOperationException ex)
            {
                return ApiResults.InvalidOperation(ex);
            }
        });

        admin.MapDelete("/users/{id:guid}", async (Guid id, IAdministrationService administration, CancellationToken cancellationToken) =>
        {
            await administration.DeleteUserAsync(id, cancellationToken);
            return Results.NoContent();
        });

        return api;
    }
}
