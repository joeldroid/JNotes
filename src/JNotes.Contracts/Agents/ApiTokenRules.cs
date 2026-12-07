namespace JNotes.Contracts.Agents;

/// <summary>The limits on access tokens, shared so the page and Core can't drift.</summary>
public static class ApiTokenRules
{
    /// <summary>Tokens a user may hold at once.</summary>
    public const int MaxTokensPerUser = 10;

    public const int MaxNameLength = 100;

    /// <summary>The longest expiry that can be chosen, in days (ten years).</summary>
    public const int MaxExpiryDays = 3650;

    /// <summary>What the token page offers by default, in days.</summary>
    public const int DefaultExpiryDays = 90;
}
