using JNotes.Client.Layout;

namespace JNotes.ApiTests;

public class NoteRouteTests
{
    private static readonly Guid Id = Guid.Parse("3f9a1c2e-8b4d-4e6f-9a0b-1c2d3e4f5a6b");

    [Fact]
    public void The_new_note_route_is_a_draft() => Assert.Equal(new NoteRoute(null, true), NoteRoute.Parse("notes/new"));

    [Fact]
    public void A_note_route_is_Reading() => Assert.Equal(new NoteRoute(Id, false), NoteRoute.Parse($"notes/{Id}"));

    [Fact]
    public void An_edit_route_is_Edit() => Assert.Equal(new NoteRoute(Id, true), NoteRoute.Parse($"notes/{Id}/edit"));

    [Fact]
    public void Case_does_not_matter() =>
        Assert.Equal(new NoteRoute(Id, true), NoteRoute.Parse($"Notes/{Id.ToString().ToUpperInvariant()}/EDIT"));

    [Theory]
    [InlineData("?q=zz")]
    [InlineData("#jn-h-1")]
    [InlineData("/")]
    [InlineData("/?q=zz#top")]
    public void A_query_fragment_and_trailing_slash_are_ignored(string suffix)
    {
        Assert.Equal(new NoteRoute(Id, false), NoteRoute.Parse($"notes/{Id}{suffix}"));
        Assert.Equal(new NoteRoute(null, true), NoteRoute.Parse($"notes/new{suffix}"));
    }

    [Theory]
    [InlineData("notes/3f9a1c2e-8b4d-4e6f-9a0b-1c2d3e4f5a6b/pdf")]
    [InlineData("notes/00000000-0000-0000-0000-000000000000")]
    [InlineData("notes/new/text")]
    [InlineData("notes/abc")]
    [InlineData("notes")]
    [InlineData("trash")]
    [InlineData("")]
    [InlineData("settings")]
    [InlineData("tags")]
    [InlineData("tags?path=notes%2Fnew")]
    [InlineData("tags?untagged=true")]
    public void Anything_else_is_not_a_note(string path) => Assert.Null(NoteRoute.Parse(path));
}
