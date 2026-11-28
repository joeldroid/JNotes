using JNotes.Contracts.Api;

namespace JNotes.Web.Api;

internal static class NoteEndpoints
{
    public static IEndpointRouteBuilder MapNoteEndpoints(this IEndpointRouteBuilder api)
    {
        var notes = api.MapGroup("/notes");

        notes.MapGet("", async (string? q, string? tag, NoteListScope? scope, int? limit, INoteService service, CancellationToken cancellationToken) =>
        {
            if (limit is < 1)
            {
                return ApiResults.Validation("limit must be at least 1.");
            }

            var list = await service.ListAsync(new NoteSearchQuery(q, tag, scope ?? NoteListScope.All, limit), cancellationToken);
            return Results.Ok(list);
        });

        notes.MapGet("/tags", async (INoteService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.GetDistinctTagsAsync(cancellationToken)));

        notes.MapGet("/tag-suggestions", async (string? term, string[]? exclude, int? limit, INoteService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.SuggestTagsAsync(term, exclude ?? [], Math.Clamp(limit ?? 10, 1, 50), cancellationToken)));

        notes.MapGet("/{id:guid}", async (Guid id, INoteService service, CancellationToken cancellationToken) =>
            Results.Ok(await service.GetWithAccessAsync(id, cancellationToken)));

        notes.MapPost("", async (CreateNoteRequest request, INoteService service, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(request.Title))
            {
                return ApiResults.Validation("A title is required.");
            }

            var note = await service.CreateAsync(request.Title, request.Tags ?? [], request.Body ?? "", cancellationToken);
            return Results.Created($"/api/notes/{note.Id}", note);
        });

        notes.MapPut("/{id:guid}", async (Guid id, AutosaveNoteRequest request, INoteService service, CancellationToken cancellationToken) =>
        {
            if (request.Note is null || request.Note.Id != id)
            {
                return ApiResults.Validation("The note id doesn't match the URL.");
            }

            try
            {
                return Results.Ok(await service.AutosaveAsync(request.Note, request.Scope, cancellationToken));
            }
            catch (IOException)
            {
                // An Edit recipient's compare-and-swap kept colliding with another writer (see NoteService.ReplaceBodyAsync).
                return ApiResults.Problem(
                    StatusCodes.Status409Conflict,
                    ApiErrorCodes.SaveConflict,
                    "Someone else saved this note at the same moment. Try again.");
            }
        });

        // Own folder only: for a note the caller doesn't own this is a no-op, never a delete.
        notes.MapDelete("/{id:guid}", async (Guid id, INoteService service, CancellationToken cancellationToken) =>
        {
            await service.TrashAsync(id, cancellationToken);
            return Results.NoContent();
        });

        return api;
    }
}
