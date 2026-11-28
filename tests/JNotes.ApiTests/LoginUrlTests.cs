using JNotes.Client.Auth;

namespace JNotes.ApiTests;

public class LoginUrlTests
{
    [Fact]
    public void An_empty_path_omits_the_returnUrl_query() => Assert.Equal("/login", LoginUrl.For(""));

    [Fact]
    public void A_path_is_escaped_into_returnUrl() =>
        Assert.Equal("/login?returnUrl=%2Fnotes%2Fabc%3Fq%3Dx", LoginUrl.For("notes/abc?q=x"));

    [Fact]
    public void A_query_only_path_is_the_root_and_omits_the_returnUrl_query() => Assert.Equal("/login", LoginUrl.For("?q=zz"));

    [Fact]
    public void A_fragment_only_path_is_the_root_and_omits_the_returnUrl_query() => Assert.Equal("/login", LoginUrl.For("#top"));

    [Fact]
    public void A_deep_path_with_a_query_keeps_both_in_returnUrl() =>
        Assert.Equal("/login?returnUrl=%2Fnotes%2Fabc%2Fedit%3Fq%3Dzz", LoginUrl.For("notes/abc/edit?q=zz"));

    [Fact]
    public void A_non_root_path_with_a_fragment_keeps_it_in_returnUrl() =>
        Assert.Equal("/login?returnUrl=%2Ftrash%23top", LoginUrl.For("trash#top"));
}
