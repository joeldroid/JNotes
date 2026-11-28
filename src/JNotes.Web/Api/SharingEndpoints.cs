using JNotes.Contracts.Api;

namespace JNotes.Web.Api;

internal static class SharingEndpoints
{
    public static IEndpointRouteBuilder MapSharingEndpoints(this IEndpointRouteBuilder api)
    {
        var notes = api.MapGroup("/notes/{id:guid}");

        notes.MapGet("/shares", async (Guid id, INoteSharingService sharing, CancellationToken cancellationToken) =>
            Results.Ok(await sharing.ListSharesAsync(id, cancellationToken)));

        // Core clamps the limit; the term never matches on or returns an email.
        notes.MapGet("/share-candidates", async (Guid id, string? term, int? limit, INoteSharingService sharing, CancellationToken cancellationToken) =>
            Results.Ok(await sharing.SearchRecipientsAsync(id, term, limit ?? 10, cancellationToken)));

        notes.MapPut("/shares/{userId:guid}", async (Guid id, Guid userId, SetShareRequest request, INoteSharingService sharing, CancellationToken cancellationToken) =>
        {
            try
            {
                await sharing.ShareAsync(id, userId, request.Permission, cancellationToken);
                return Results.NoContent();
            }
            catch (InvalidOperationException ex)
            {
                return ApiResults.InvalidOperation(ex);
            }
        });

        notes.MapDelete("/shares/{userId:guid}", async (Guid id, Guid userId, INoteSharingService sharing, CancellationToken cancellationToken) =>
        {
            await sharing.UnshareAsync(id, userId, cancellationToken);
            return Results.NoContent();
        });

        notes.MapPost("/leave", async (Guid id, INoteSharingService sharing, CancellationToken cancellationToken) =>
        {
            await sharing.LeaveAsync(id, cancellationToken);
            return Results.NoContent();
        });

        return api;
    }
}
