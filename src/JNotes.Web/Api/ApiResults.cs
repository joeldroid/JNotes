using JNotes.Contracts.Api;

namespace JNotes.Web.Api;

/// <summary>Builds the error responses of <c>/api</c>: ProblemDetails with a stable <c>code</c> extension (see <see cref="ApiProblem"/>).</summary>
internal static class ApiResults
{
    public static IResult Problem(int status, string code, string detail) =>
        Results.Problem(
            statusCode: status,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    public static IResult Validation(string detail) =>
        Problem(StatusCodes.Status400BadRequest, ApiErrorCodes.Validation, detail);

    public static IResult InvalidOperation(InvalidOperationException exception) =>
        Problem(StatusCodes.Status400BadRequest, ApiErrorCodes.InvalidOperation, exception.Message);
}
