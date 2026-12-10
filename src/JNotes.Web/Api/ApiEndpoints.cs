namespace JNotes.Web.Api;

internal static class ApiEndpoints
{
    /// <summary>
    /// Maps the private REST API the browser client talks to (see <c>JNotes.Contracts.Api.ApiRoutes</c>). Everything requires
    /// authentication unless it says otherwise; every non-GET also needs the antiforgery header. The current user comes from
    /// the cookie principal through <c>ICurrentUserContext</c> (a request scope, where HttpContext always exists) and Core
    /// performs every access check.
    /// Admin operations live only under /api/admin (AdminEndpoints), behind the AdminOnly policy, and Core re-checks the live role.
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
        api.MapAdminEndpoints();

        return app;
    }
}
