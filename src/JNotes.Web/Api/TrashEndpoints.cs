namespace JNotes.Web.Api;

internal static class TrashEndpoints
{
    public static IEndpointRouteBuilder MapTrashEndpoints(this IEndpointRouteBuilder api)
    {
        var trash = api.MapGroup("/trash");

        trash.MapGet("", async (INoteService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.ListTrashAsync(cancellationToken)));

        trash.MapPost("/{id:guid}/restore", async (Guid id, INoteService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.RestoreAsync(id, cancellationToken)));

        trash.MapDelete("/{id:guid}", async (Guid id, INoteService service, CancellationToken cancellationToken) =>
        {
            await service.PurgeAsync(id, cancellationToken);
            return Results.NoContent();
        });

        return api;
    }
}
