using JNotes.Client.Auth;
using Microsoft.Extensions.Logging;

namespace JNotes.Client.Time;

/// <summary>The display time zone the server reported in the session (its <c>TZ</c> setting), UTC if the browser doesn't know it.</summary>
public sealed class SessionTimeZoneProvider : IAppTimeZoneProvider
{
    public SessionTimeZoneProvider(ClientSession session, ILogger<SessionTimeZoneProvider> logger)
    {
        var id = session.Current.TimeZoneId;
        try
        {
            TimeZone = TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            logger.LogWarning(ex, "Unknown or invalid time zone '{TimeZoneId}' — falling back to UTC.", id);
            TimeZone = TimeZoneInfo.Utc;
        }
    }

    public TimeZoneInfo TimeZone { get; }

    public DateTimeOffset ToAppTimeZone(DateTimeOffset utcValue) => TimeZoneInfo.ConvertTime(utcValue, TimeZone);
}
