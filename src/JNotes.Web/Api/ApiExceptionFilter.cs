using JNotes.Contracts.Api;
using JNotes.Web.Auth;

namespace JNotes.Web.Api;

/// <summary>
/// Turns every exception escaping an <c>/api</c> handler into a JSON problem response, so an error can never become an
/// HTML page or a redirect. Known domain exceptions get their status and code from <see cref="ApiErrorMapper"/>;
/// anything else is logged at Error and answered with a generic 500 (the exception message may carry internals).
/// It deliberately sets no caching headers: <c>Cache-Control: no-store</c> for all of <c>/api</c> is applied in <c>Program.cs</c>
/// (<c>OnStarting</c>), because a header set up front makes antiforgery's own no-cache headers on <c>/api/session</c> log a warning.
/// The one header it sets is <c>Retry-After</c>, for a <see cref="TooManyAttemptsException"/>.
/// </summary>
internal sealed class ApiExceptionFilter(ILogger<ApiExceptionFilter> logger) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;

        try
        {
            return await next(context);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            return Results.Empty;
        }
        catch (Exception ex)
        {
            if (ApiErrorMapper.Map(ex) is var (status, code))
            {
                if (ex is TooManyAttemptsException { RetryAfter: { } delay })
                {
                    http.Response.Headers.RetryAfter = RetryAfterHeader.Seconds(delay);
                }

                // ex.Message is user-visible: see the contract on ApiErrorMapper.
                return ApiResults.Problem(status, code, ex.Message);
            }

            logger.LogError(ex, "Unhandled exception in {Method} {Path}.", http.Request.Method, http.Request.Path);
            return ApiResults.Problem(
                StatusCodes.Status500InternalServerError, ApiErrorCodes.ServerError, "An unexpected error occurred.");
        }
    }
}
