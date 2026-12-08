using JNotes.Web.Hosting;

namespace JNotes.ApiTests;

public class AppVersionTests
{
    [Theory]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("1.2.3+0f9a1c7e", "1.2.3")]
    [InlineData("0.0.0-dev+0f9a1c7e", "0.0.0-dev")]
    [InlineData(null, "0.0.0-dev")]
    [InlineData("", "0.0.0-dev")]
    [InlineData("+0f9a1c7e", "0.0.0-dev")]
    public void Normalize_drops_the_commit_and_falls_back_to_the_development_version(string? informational, string expected) =>
        Assert.Equal(expected, AppVersion.Normalize(informational));
}
