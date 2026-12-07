using JNotes.Core.Agents;

namespace JNotes.Tests.Agents;

public class ApiTokenSecretTests
{
    [Fact]
    public void Generate_makes_jnt_plus_43_base64url_characters()
    {
        var secret = ApiTokenSecret.Generate();

        Assert.StartsWith("jnt_", secret);
        Assert.Equal(4 + 43, secret.Length);
        Assert.All(secret[4..], c => Assert.True(char.IsAsciiLetterOrDigit(c) || c is '-' or '_', $"unexpected character {c}"));
        Assert.True(ApiTokenSecret.LooksLikeSecret(secret));
    }

    [Fact]
    public void Generate_never_repeats()
    {
        var secrets = Enumerable.Range(0, 200).Select(_ => ApiTokenSecret.Generate()).ToHashSet();

        Assert.Equal(200, secrets.Count);
    }

    [Fact]
    public void Hash_is_lowercase_hex_sha256()
    {
        // The SHA-256 test vector for "abc".
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", ApiTokenSecret.Hash("abc"));
        Assert.Equal(64, ApiTokenSecret.Hash(ApiTokenSecret.Generate()).Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("jnt_")]
    [InlineData("jnt_short")]
    [InlineData("abc_0123456789012345678901234567890123456789012")]
    [InlineData("JNT_0123456789012345678901234567890123456789012")]
    [InlineData("jnt_012345678901234567890123456789012345678901=")]
    [InlineData("jnt_01234567890123456789012345678901234567890+/")]
    [InlineData("jnt_01234567890123456789012345678901234567890123")]
    public void LooksLikeSecret_rejects_anything_the_generator_could_not_have_made(string? value)
    {
        Assert.False(ApiTokenSecret.LooksLikeSecret(value));
    }
}
