using JNotes.Contracts.Api;

namespace JNotes.Web.Api;

internal static class ImageUploadEndpoints
{
    public static IEndpointRouteBuilder MapImageUploadEndpoints(this IEndpointRouteBuilder api)
    {
        // Raw body (application/octet-stream), not multipart: no form parsing, no form antiforgery coupling. Core still checks
        // the magic bytes and enforces the size cap while streaming; Content-Length is only an early refusal.
        api.MapPost("/images", async (HttpRequest request, IImageUploadService images, CancellationToken cancellationToken) =>
        {
            if (TooLarge(request) is { } refused)
            {
                return refused;
            }

            var fileName = await images.SaveAsync(request.Body, cancellationToken);
            return Results.Created("/images/" + fileName, new ImageUploadResult(fileName));
        });

        // An Edit recipient's upload: stored in the note owner's folder (INoteService.SaveImageAsync).
        api.MapPost("/notes/{id:guid}/images", async (Guid id, HttpRequest request, INoteService notes, CancellationToken cancellationToken) =>
        {
            if (TooLarge(request) is { } refused)
            {
                return refused;
            }

            var fileName = await notes.SaveImageAsync(id, request.Body, cancellationToken);
            return Results.Created($"/notes/{id}/images/{fileName}", new ImageUploadResult(fileName));
        });

        return api;
    }

    private static IResult? TooLarge(HttpRequest request) =>
        request.ContentLength > ImageFormat.MaxBytes
            ? ApiResults.Problem(StatusCodes.Status413PayloadTooLarge, ApiErrorCodes.ImageTooLarge, new ImageTooLargeException().Message)
            : null;
}
