using System.Text.RegularExpressions;
using JNotes.Core.Users;

namespace JNotes.Tests.Users;

public class SecurityStampTests
{
    [Fact]
    public void New_returns_32_lowercase_hex_characters() =>
        Assert.Matches(new Regex("^[0-9a-f]{32}$"), SecurityStamp.New());

    [Fact]
    public void New_returns_a_different_stamp_each_time() =>
        Assert.NotEqual(SecurityStamp.New(), SecurityStamp.New());

    [Fact]
    public void Matches_only_an_identical_stamp()
    {
        Assert.False(SecurityStamp.Matches(null, "abc"));
        Assert.False(SecurityStamp.Matches("abc", null));
        Assert.False(SecurityStamp.Matches("", ""));
        Assert.False(SecurityStamp.Matches("abc", "abcd"));
        Assert.False(SecurityStamp.Matches("abc", "ABC"));
        Assert.True(SecurityStamp.Matches("abc", "abc"));
    }
}
