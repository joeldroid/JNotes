using System.Security.Cryptography;
using System.Text;

namespace JNotes.Core.Users;

/// <summary>
/// The per-account security stamp: a random value stored on the account and copied into the auth cookie,
/// rotated whenever the password changes so every older session stops validating.
/// </summary>
public static class SecurityStamp
{
    public const int Length = 32;

    /// <summary>A new stamp: 32 lowercase hex characters (128 bits from the OS CSPRNG).</summary>
    public static string New() => RandomNumberGenerator.GetHexString(Length, lowercase: true);

    /// <summary>Constant-time comparison; a missing or empty value never matches.</summary>
    public static bool Matches(string? presented, string? stored)
    {
        if (string.IsNullOrEmpty(presented) || string.IsNullOrEmpty(stored))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(stored));
    }
}
