using System.Globalization;

namespace JNotes.Web.Auth;

/// <summary>The <c>Retry-After</c> value for a refused password attempt: whole seconds, rounded up, at least 1.</summary>
internal static class RetryAfterHeader
{
    public static string Seconds(TimeSpan delay) =>
        Math.Max(1, (int)Math.Ceiling(delay.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
}
