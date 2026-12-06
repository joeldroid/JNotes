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
            [TagLinks.For("Home"), TagLinks.For("Home/garden"), TagLinks.For("Home/garden/beds")],
            crumbs.Select(c => c.Href));
    }

    [Fact]
    public void Crumbs_of_an_empty_tag_is_empty() => Assert.Empty(TagLinks.Crumbs(""));
}
