namespace JNotes.Contracts.Api;

public static class ApiHeaders
{
    /// <summary>The request header carrying the antiforgery token on every non-GET <c>/api</c> call.</summary>
    public const string Antiforgery = "X-CSRF-TOKEN";
}
