using JNotes.Client.Components;
using JNotes.Client.Layout;

namespace JNotes.ApiTests;

public class PageTabRouteTests
{
    [Theory]
    [InlineData("", "/")]
    [InlineData("trash", "/trash")]
    [InlineData("?q=a", "/?q=a")]
    [InlineData("tags?path=a%2Fb#x", "/tags?path=a%2Fb")]
    [InlineData("#frag", "/")]
    public void Normalize_adds_the_slash_and_drops_the_fragment(string relative, string expected) =>
        Assert.Equal(expected, PageTabRoute.Normalize(relative));

    [Theory]
    [InlineData("/", "All notes")]
    [InlineData("/?q=x", "Search")]
    [InlineData("/?q=", "All notes")]
    [InlineData("/?q=+", "All notes")]
    [InlineData("/?q=%20", "All notes")]
    [InlineData("/shared", "Shared with me")]
    [InlineData("/SHARED/", "Shared with me")]
    [InlineData("/trash", "Trash")]
    [InlineData("/tags", "Tags")]
    [InlineData("/tags?untagged=true", "Notes without a tag")]
    [InlineData("/tags?untagged=TRUE", "Notes without a tag")]
    [InlineData("/tags?untagged=1", "Tags")]
    [InlineData("/tags?path=home%2Fgarden", "home / garden")]
    [InlineData("/tags?path=%2F%2F", "Tags")]
    // A broken escape stays as typed, which is also what the tag page's heading shows.
    [InlineData("/tags?path=%E0%A4", "%E0%A4")]
    [InlineData("/account", "My account")]
    [InlineData("/account/change-password", "Change password")]
    [InlineData("/account/agents", "Connected agents")]
    [InlineData("/settings", "Administration")]
    [InlineData("/access-denied", "Access denied")]
    [InlineData("/not-found", "Not found")]
    [InlineData("/whatever", "Not found")]
    [InlineData("/notes/abc", "Not found")]
    public void The_title_is_the_pages_heading(string url, string expected) => Assert.Equal(expected, PageTabRoute.Title(url));

    [Theory]
    [InlineData("/", IconName.Files)]
    [InlineData("/?q=x", IconName.Search)]
    [InlineData("/shared", IconName.Users)]
    [InlineData("/trash", IconName.Trash)]
    [InlineData("/tags?path=x", IconName.Tags)]
    [InlineData("/account", IconName.User)]
    [InlineData("/account/change-password", IconName.User)]
    [InlineData("/account/agents", IconName.User)]
    [InlineData("/settings", IconName.Settings)]
    [InlineData("/whatever", IconName.FileText)]
    public void The_icon_follows_the_page(string url, IconName expected) => Assert.Equal(expected, PageTabRoute.Icon(url));

    [Theory]
    [InlineData("/?q=secret", "/")]
    [InlineData("/tags?path=x", "/tags")]
    [InlineData("/Settings/", "/settings")]
    [InlineData("/whatever", "/")]
    [InlineData("/not-found", "/")]
    [InlineData("/account/agents", "/account/agents")]
    public void Only_an_allowlisted_path_without_a_query_is_stored(string url, string expected) =>
        Assert.Equal(expected, PageTabRoute.StorablePath(url));

    [Theory]
    [InlineData("/", "/")]
    [InlineData("/shared", "/shared")]
    [InlineData("/trash", "/trash")]
    [InlineData("/tags", "/tags")]
    [InlineData("/account", "/account")]
    [InlineData("/account/change-password", "/account/change-password")]
    [InlineData("/account/agents", "/account/agents")]
    [InlineData("/settings", "/settings")]
    [InlineData("/TRASH", "/trash")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("/login", null)]
    [InlineData("/logout", null)]
    [InlineData("//evil.example", null)]
    [InlineData("https://example.com/", null)]
    [InlineData("/tags?path=x", null)]
    [InlineData("/#x", null)]
    public void A_stored_path_is_only_an_allowlisted_one(string? stored, string? expected) =>
        Assert.Equal(expected, PageTabRoute.CanonicalStoredPath(stored));

    [Fact]
    public void A_long_stored_path_is_refused() => Assert.Null(PageTabRoute.CanonicalStoredPath("/" + new string('a', 99)));

    [Theory]
    [InlineData("/settings", true)]
    [InlineData("/settings?x=1", true)]
    [InlineData("/", false)]
    [InlineData("/account", false)]
    [InlineData("/settingsx", false)]
    public void Only_Administration_is_a_server_page(string url, bool expected) =>
        Assert.Equal(expected, PageTabRoute.IsServerPage(url));
}
