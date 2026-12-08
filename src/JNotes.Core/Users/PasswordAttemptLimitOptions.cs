namespace JNotes.Core.Users;

/// <summary>
/// The limits on failed password attempts (<see cref="PasswordAttemptLimiter"/>). The defaults are the product's numbers; there
/// is no environment variable, and only a test host overrides them.
/// </summary>
public sealed class PasswordAttemptLimitOptions
{
    /// <summary>Failed attempts one account name may make within <see cref="AccountWindow"/>.</summary>
    public int AccountMaxFailures { get; set; } = 10;

    public TimeSpan AccountWindow { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Failed sign-ins one public client address may make within <see cref="ClientWindow"/>, across all accounts.</summary>
    public int ClientMaxFailures { get; set; } = 50;

    public TimeSpan ClientWindow { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Names no account has that are tracked at once; when full, the oldest is dropped. Existing accounts are counted apart and
    /// aren't capped (there is at most one entry per user).
    /// </summary>
    public int MaxTrackedUnknownNames { get; set; } = 50_000;

    /// <summary>Client addresses tracked at once; when full, an untracked address is simply not limited.</summary>
    public int MaxTrackedClients { get; set; } = 50_000;
}
