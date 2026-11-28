using System.Security.Claims;
using JNotes.Contracts.Api;
using JNotes.Core.Export;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Options;

namespace JNotes.Web.Api;

internal static class SessionEndpoints
{
    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder api)
    {
        // Anonymous: the browser asks who it is before anything else loads. An anonymous caller gets no antiforgery token.
        api.MapGet("/session", (HttpContext context, IAntiforgery antiforgery, IAppTimeZoneProvider timeZone, IOptions<PdfExportOptions> pdf) =>
        {
            var user = context.User;
            var pdfEnabled = pdf.Value.IsEnabled;
            var timeZoneId = IanaId(timeZone.TimeZone);

            if (user.Identity?.IsAuthenticated != true)
            {
                return Results.Ok(new SessionInfo(false, null, null, null, null, timeZoneId, pdfEnabled));
            }

            var userId = Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : (Guid?)null;
            var token = antiforgery.GetAndStoreTokens(context).RequestToken;
            return Results.Ok(new SessionInfo(
                true,
                userId,
                user.FindFirstValue(ClaimTypes.Name),
                user.FindFirstValue(ClaimTypes.Role),
                token,
                timeZoneId,
                pdfEnabled));
        }).AllowAnonymous();

        return api;
    }

    /// <summary>The browser's time zone database is IANA; a Windows host's <c>TZ</c> may resolve to a Windows id.</summary>
    private static string IanaId(TimeZoneInfo timeZone)
    {
        if (timeZone.HasIanaId)
        {
            return timeZone.Id;
        }

        return TimeZoneInfo.TryConvertWindowsIdToIanaId(timeZone.Id, out var iana) && iana is not null ? iana : timeZone.Id;
    }
}
