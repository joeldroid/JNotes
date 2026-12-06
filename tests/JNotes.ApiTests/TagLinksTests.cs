using JNotes.Client.Notes;

namespace JNotes.ApiTests;

public class TagLinksTests
{
    private const string Prefix = "/tags?path=";

    [Fact]
    public void For_escapes_the_normalized_path() =>
        Assert.Equal("/tags?path=home%2Fgarden", TagLinks.For("home/garden"));

    [Theory]
    [InlineData("a?b")]
    [InlineData("a#b")]
    [InlineData("50% & more")]
    [InlineData("c++")]
    [InlineData("é")]
    public void For_escapes_special_characters(string tag)
    {
        var href = TagLinks.For(tag);

        Assert.StartsWith(Prefix, href);
        var value = href[Prefix.Length..];
        Assert.Equal(tag, Uri.UnescapeDataString(value));
        Assert.Equal(-1, value.IndexOfAny(['?', '#', '&', '+', ' ']));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("///")]
    public void For_an_empty_tag_is_the_index(string tag) => Assert.Equal(TagLinks.IndexHref, TagLinks.For(tag));

    [Fact]
    public void Crumbs_link_each_prefix_in_the_given_spelling()
    {
        var crumbs = TagLinks.Crumbs("Home/ garden /beds");

        Assert.Equal(["Home", "garden", "beds"], crumbs.Select(c => c.Label));
        Assert.Equal(
            ["/tags?path=Home", "/tags?path=Home%2Fgarden", "/tags?path=Home%2Fgarden%2Fbeds"],
            crumbs.Select(c => c.Href));
    }

    [Fact]
    public void Dot_segments_stay_in_the_query_value_where_the_browser_never_normalises_them() =>
        Assert.Equal("/tags?path=a%2F..%2Fb", TagLinks.For("a/../b"));

    [Fact]
    public void Crumbs_of_an_empty_tag_is_empty() => Assert.Empty(TagLinks.Crumbs(""));
}
