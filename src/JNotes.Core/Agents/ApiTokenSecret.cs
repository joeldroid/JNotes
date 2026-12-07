using System.Security.Cryptography;
using System.Text;

namespace JNotes.Core.Agents;

/// <summary>
/// The secret format of an access token and how it is stored. Pure helpers. The secret is <c>jnt_</c> plus 32 random
/// bytes in unpadded base64url; the recognisable prefix lets secret scanners catch a leak. Only <see cref="Hash"/> of it is
/// ever stored. A fast hash is right here: the secret is long and random, unlike a password.
/// </summary>
public static class ApiTokenSecret
{
    public const string Prefix = "jnt_";

    public const int RandomByteCount = 32;

    /// <summary>A fresh secret from the operating system's CSPRNG.</summary>
    public static string Generate() => Prefix + Base64Url(RandomNumberGenerator.GetBytes(RandomByteCount));

    /// <summary>Lowercase hex SHA-256 (64 characters) of the secret's UTF-8 bytes.</summary>
    public static string Hash(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    /// <summary>Whether <paramref name="value"/> has the shape of a secret this class generates (a cheap check before any database call).</summary>
    public static bool LooksLikeSecret(string? value) =>
        value is not null
        && value.StartsWith(Prefix, StringComparison.Ordinal)
        && value.Length == Prefix.Length + EncodedLength
        && value.AsSpan(Prefix.Length).IndexOfAnyExcept(Base64UrlAlphabet) < 0;

    // 32 bytes -> 43 base64url characters without padding.
    private const int EncodedLength = 43;

    private static readonly System.Buffers.SearchValues<char> Base64UrlAlphabet =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
