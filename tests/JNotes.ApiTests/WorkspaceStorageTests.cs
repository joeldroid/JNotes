using System.Text.Json;
using JNotes.Client.Layout;

namespace JNotes.ApiTests;

public class WorkspaceStorageTests
{
    [Fact]
    public void A_snapshot_survives_a_round_trip()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var snapshot = new WorkspaceSnapshot(
            WorkspaceStorage.CurrentVersion, true, false, ["recent", "tag:HOME/RENOVATION"],
            [new WorkspaceTab(first, false), new WorkspaceTab(second, true)], second);

        var read = WorkspaceStorage.Parse(WorkspaceStorage.Serialize(snapshot));

        Assert.True(read.LeftCollapsed);
        Assert.False(read.RightCollapsed);
        Assert.Equal(snapshot.ExpandedFolders, read.ExpandedFolders);
        Assert.Equal(snapshot.Tabs, read.Tabs);
        Assert.Equal(second, read.ActiveNoteId);
    }

    [Fact]
    public void A_collapsed_tags_group_survives_a_round_trip()
    {
        var snapshot = WorkspaceStorage.Empty with { TagsCollapsed = true };

        var read = WorkspaceStorage.Parse(WorkspaceStorage.Serialize(snapshot));

        Assert.True(read.TagsCollapsed);
        Assert.False(WorkspaceStorage.Parse(WorkspaceStorage.Serialize(WorkspaceStorage.Empty)).TagsCollapsed);
    }

    [Fact]
    public void Data_stored_before_the_tags_group_existed_still_reads_with_the_group_open()
    {
        var read = WorkspaceStorage.Parse("""{"version":1,"leftCollapsed":true,"expandedFolders":[],"tabs":[]}""");

        Assert.True(read.LeftCollapsed);
        Assert.False(read.TagsCollapsed);
    }

    [Fact]
    public void A_page_tab_path_survives_a_round_trip()
    {
        var snapshot = WorkspaceStorage.Empty with { PageTabPath = "/trash" };

        Assert.Equal("/trash", WorkspaceStorage.Parse(WorkspaceStorage.Serialize(snapshot)).PageTabPath);
    }

    [Fact]
    public void Data_stored_before_the_page_tab_existed_reads_with_it_closed()
    {
        var read = WorkspaceStorage.Parse("""{"version":1,"leftCollapsed":true,"expandedFolders":[],"tabs":[]}""");

        Assert.True(read.LeftCollapsed);
        Assert.Null(read.PageTabPath);
    }

    [Theory]
    [InlineData("//evil")]
    [InlineData("/login")]
    [InlineData("/?q=x")]
    [InlineData("https://example.com/")]
    [InlineData("/tags?path=x")]
    public void A_stored_page_tab_path_is_only_an_allowlisted_path(string path)
    {
        var id = Guid.NewGuid();

        var read = WorkspaceStorage.Parse(
            $$"""{"version":1,"expandedFolders":["recent"],"tabs":[{"noteId":"{{id}}"}],"pageTabPath":"{{path}}"}""");

        Assert.NotSame(WorkspaceStorage.Empty, read);
        Assert.Null(read.PageTabPath);
        Assert.Equal(["recent"], read.ExpandedFolders);
        Assert.Equal([new WorkspaceTab(id, false)], read.Tabs);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"version":2,"expandedFolders":[],"tabs":[]}""")]
    [InlineData("""{"version":1,"leftCollapsed":true,"expandedFolders":null,"tabs":[]}""")]
    [InlineData("""{"version":1,"leftCollapsed":true,"expandedFolders":[],"tabs":null}""")]
    [InlineData("""{"version":1,"leftCollapsed":true}""")]
    [InlineData("""{"version":1,"expandedFolders":[],"tabs":[{"noteId":"nonsense"}]}""")]
    public void Anything_unreadable_is_the_default_layout(string? json) => Assert.Same(WorkspaceStorage.Empty, WorkspaceStorage.Parse(json));

    [Fact]
    public void Tabs_are_clamped_to_twenty_distinct_notes()
    {
        var ids = Enumerable.Range(0, 25).Select(_ => Guid.NewGuid()).ToList();
        WorkspaceTab[] tabs =
        [
            new(Guid.Empty, false),
            new(ids[0], false),
            new(ids[0], true),
            .. ids.Skip(1).Select(id => new WorkspaceTab(id, false)),
        ];

        var read = Parse(tabs: tabs, active: ids[24]);

        Assert.Equal(ids.Take(NoteTabs.MaxTabs), read.Tabs.Select(tab => tab.NoteId));
        Assert.False(read.Tabs[0].Edit);
        Assert.Null(read.ActiveNoteId); // clamped away
    }

    [Fact]
    public void Null_entries_are_dropped()
    {
        var id = Guid.NewGuid();

        var read = WorkspaceStorage.Parse($$"""{"version":1,"expandedFolders":[null,"","recent"],"tabs":[null,{"noteId":"{{id}}"}]}""");

        Assert.Equal(["recent"], read.ExpandedFolders);
        Assert.Equal([new WorkspaceTab(id, false)], read.Tabs);
    }

    [Fact]
    public void An_active_note_that_is_not_a_tab_is_forgotten() =>
        Assert.Null(Parse(tabs: [new WorkspaceTab(Guid.NewGuid(), false)], active: Guid.NewGuid()).ActiveNoteId);

    [Fact]
    public void Folder_keys_are_clamped_in_number_and_length()
    {
        var folders = new[] { new string('x', 1025), new string('y', 1024), "TAG:A", "tag:a" }
            .Concat(Enumerable.Range(0, 600).Select(i => $"tag:{i}"))
            .ToList();

        var read = Parse(folders: folders);

        Assert.Equal(500, read.ExpandedFolders.Count);
        Assert.Equal(new string('y', 1024), read.ExpandedFolders[0]);
        Assert.Equal("TAG:A", read.ExpandedFolders[1]);
        Assert.Equal("tag:0", read.ExpandedFolders[2]);
    }

    private static WorkspaceSnapshot Parse(IReadOnlyList<string>? folders = null, IReadOnlyList<WorkspaceTab>? tabs = null, Guid? active = null) =>
        WorkspaceStorage.Parse(JsonSerializer.Serialize(
            new WorkspaceSnapshot(WorkspaceStorage.CurrentVersion, false, false, folders ?? [], tabs ?? [], active),
            JsonSerializerOptions.Web));
}
