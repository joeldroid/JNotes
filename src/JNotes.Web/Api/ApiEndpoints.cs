namespace JNotes.Web.Api;

internal static class ApiEndpoints
{
    /// <summary>
    /// Maps the private REST API the browser client talks to (see <c>JNotes.Contracts.Api.ApiRoutes</c>). Everything requires
    /// authentication unless it says otherwise; every non-GET also needs the antiforgery header. The current user comes from
    /// the cookie principal through <c>ICurrentUserContext</c> (a request scope, where HttpContext always exists, so the
    /// Blazor Server <c>ICurrentUserContext</c> gotcha doesn't apply) and Core performs every access check.
    /// There are deliberately no admin, user-management, settings, reconcile or image-cleanup endpoints.
    /// </summary>
    public static IEndpointRouteBuilder MapJNotesApi(this IEndpointRouteBuilder app)
    {
        // Added first = outermost, so the exception filter also covers the antiforgery filter's own failures.
        var api = app.MapGroup("/api")
            .RequireAuthorization()
            .AddEndpointFilter<ApiExceptionFilter>()
            .AddEndpointFilter<ApiAntiforgeryFilter>();

        api.MapSessionEndpoints();
        api.MapAccountEndpoints();
        api.MapNoteEndpoints();
        api.MapTrashEndpoints();
        api.MapSharingEndpoints();
        api.MapImageUploadEndpoints();

        return app;
    }
}
