using JNotes.Contracts.Api;
using Microsoft.AspNetCore.Antiforgery;

namespace JNotes.Web.Api;

/// <summary>
/// Requires a valid antiforgery token (the <see cref="ApiHeaders.Antiforgery"/> header, from <c>GET /api/session</c>) on
/// every <c>/api</c> request that isn't a safe method. The cookie now carries state-changing JSON endpoints, so same-site
/// cookies alone aren't relied on.
/// </summary>
internal sealed class ApiAntiforgeryFilter(IAntiforgery antiforgery) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var method = http.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method))
        {
            try
            {
                await antiforgery.ValidateRequestAsync(http);
            }
            catch (AntiforgeryValidationException)
            {
                return ApiResults.Problem(
                    StatusCodes.Status400BadRequest, ApiErrorCodes.Antiforgery, "The request could not be verified. Refresh and try again.");
            }
        }

        return await next(context);
    }
}
