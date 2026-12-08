namespace JNotes.Contracts.Users;

/// <summary>
/// Too many failed password attempts: the password was not checked at all, so even the right one gets this. The message is
/// written for the user and is the same whichever limit refused.
/// </summary>
public sealed class TooManyAttemptsException : Exception
{
    public TooManyAttemptsException(TimeSpan retryAfter)
        : base(MessageFor(retryAfter))
    {
        RetryAfter = retryAfter;
    }

    /// <summary>For the browser client, which has the server's message but not the delay.</summary>
    public TooManyAttemptsException(string message)
        : base(message)
    {
    }

    /// <summary>How long until attempts are allowed again; null when unknown.</summary>
    public TimeSpan? RetryAfter { get; }

    private static string MessageFor(TimeSpan retryAfter) =>
        retryAfter <= TimeSpan.FromMinutes(1)
            ? "Too many failed sign-in attempts. Try again in a minute."
            : $"Too many failed sign-in attempts. Try again in {(int)Math.Ceiling(retryAfter.TotalMinutes)} minutes.";
}
