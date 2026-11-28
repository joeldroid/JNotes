namespace JNotes.Client.Api;

/// <summary>An <c>/api</c> failure with no more specific domain exception (see <see cref="JNotesApiClient"/>).</summary>
public sealed class ApiException(int status, string? code, string? detail)
    : Exception(string.IsNullOrWhiteSpace(detail) ? $"The request failed (HTTP {status})." : detail)
{
    public int Status { get; } = status;

    public string? Code { get; } = code;

    /// <summary>
    /// The session ended (HTTP 401). <see cref="IUnauthorizedHandler"/> is already sending the browser to <c>/login</c>,
    /// so callers swallow this quietly (<c>catch (ApiException ex) when (ex.IsUnauthorized)</c>) instead of logging or
    /// showing an error; any other status is still theirs to report.
    /// </summary>
    public bool IsUnauthorized => Status == 401;
}
