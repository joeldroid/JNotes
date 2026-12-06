namespace JNotes.Tests.Notes;

public class TagTreeTests
{
    private static NoteSummary Note(string title, params string[] tags)
    {
        var now = DateTimeOffset.UtcNow;
        return new NoteSummary(Guid.NewGuid(), title, tags, now, now);
    }

    private static NoteSummary SharedNote(string title, params string[] tags) =>
        Note(title, tags) with { SharedWithMe = new SharedNoteInfo(Guid.NewGuid(), "Owner", NoteSharePermission.Read) };

    [Theory]
    [InlineData("a/b", new[] { "a", "b" })]
    [InlineData("a//b", new[] { "a", "b" })]
    [InlineData("/a/", new[] { "a" })]
    [InlineData(" a / b ", new[] { "a", "b" })]
    [InlineData("a/ /b", new[] { "a", "b" })]
    [InlineData("///", new string[0])]
    [InlineData("  ", new string[0])]
    public void PathSegments_splits_on_slashes_trims_and_drops_empty_parts(string tag, string[] expected) =>
        Assert.Equal(expected, TagTree.PathSegments(tag));

    [Fact]
    public void A_slash_nests_and_the_note_is_listed_only_at_its_own_node()
    {
        var note = Note("Kitchen", "home/renovation");

        var tree = TagTree.Build([note]);

        var home = Assert.Single(tree.Roots);
        Assert.Equal("home", home.Label);
        Assert.Equal("home", home.Path);
        Assert.Empty(home.Notes);
        Assert.Equal(1, home.Count);
        var renovation = Assert.Single(home.Children);
        Assert.Equal("renovation", renovation.Label);
        Assert.Equal("home/renovation", renovation.Path);
        Assert.Equal([note], renovation.Notes);
        Assert.Empty(tree.Untagged);
    }

    [Fact]
    public void Segments_group_case_insensitively_and_the_most_used_spelling_is_the_label()
    {
        var tree = TagTree.Build([Note("a", "work"), Note("b", "Work"), Note("c", "Work/plans")]);

        var work = Assert.Single(tree.Roots);
        Assert.Equal("Work", work.Label);
        Assert.Equal(3, work.Count);
        Assert.Equal(["a", "b"], work.Notes.Select(n => n.Title));
        Assert.Equal("Work/plans", Assert.Single(work.Children).Path);
    }

    [Fact]
    public void A_tie_between_spellings_goes_to_the_ordinal_first_one()
    {
        var first = TagTree.Build([Note("a", "work"), Note("b", "Work")]);
        var second = TagTree.Build([Note("b", "Work"), Note("a", "work")]);

        Assert.Equal("Work", Assert.Single(first.Roots).Label);
        Assert.Equal("Work", Assert.Single(second.Roots).Label);
    }

    [Fact]
    public void The_key_does_not_depend_on_the_spelling()
    {
        var lower = Assert.Single(TagTree.Build([Note("a", "work/plans")]).Roots);
        var upper = Assert.Single(TagTree.Build([Note("a", "Work/Plans")]).Roots);

        Assert.Equal(lower.Key, upper.Key);
        Assert.Equal(lower.Children[0].Key, upper.Children[0].Key);
        Assert.NotEqual(lower.Key, lower.Children[0].Key);
    }

    [Fact]
    public void Empty_segments_are_dropped_and_a_tag_without_any_is_ignored()
    {
        var tree = TagTree.Build([Note("a", "a//b"), Note("b", "/a/"), Note("c", "/")]);

        var a = Assert.Single(tree.Roots);
        Assert.Equal(["b"], a.Notes.Select(n => n.Title));
        Assert.Equal(["a"], Assert.Single(a.Children).Notes.Select(n => n.Title));
        Assert.Equal(["c"], tree.Untagged.Select(n => n.Title));
    }

    [Fact]
    public void A_note_appears_under_every_tag_and_counts_once_per_subtree()
    {
        var note = Note("both", "home/a", "home/b", "Home/A", "other");

        var tree = TagTree.Build([note]);

        // One note spells it both ways: a tie, so the ordinal-first spelling.
        Assert.Equal(["Home", "other"], tree.Roots.Select(r => r.Label));
        var home = tree.Roots[0];
        Assert.Equal(1, home.Count);
        Assert.Equal(2, home.Children.Count);
        Assert.All(home.Children, child => Assert.Equal([note], child.Notes));
        Assert.Equal([note], tree.Roots[1].Notes);
        Assert.Equal(1, tree.AllCount);
    }

    [Fact]
    public void Notes_without_a_usable_tag_are_untagged()
    {
        var tree = TagTree.Build([Note("tagged", "x"), Note("bare"), Note("blank", " ", "//")]);

        Assert.Equal(["bare", "blank"], tree.Untagged.Select(n => n.Title));
        Assert.Equal(3, tree.AllCount);
    }

    [Fact]
    public void Shared_notes_are_included_under_their_tags_and_counted()
    {
        var shared = SharedNote("theirs", "work");

        var tree = TagTree.Build([shared, Note("mine", "work"), SharedNote("loose")]);

        Assert.Equal(3, tree.AllCount);
        Assert.Equal(2, tree.SharedCount);
        Assert.Contains(shared, Assert.Single(tree.Roots).Notes);
        Assert.Equal(["loose"], tree.Untagged.Select(n => n.Title));
    }

    [Fact]
    public void Folders_sort_by_label_and_notes_by_title_with_untitled_last()
    {
        var tree = TagTree.Build(
        [
            Note("", "b"), Note("zebra", "b"), Note("Apple", "b"), Note("mango", "b"),
            Note("x", "C"), Note("y", "a"),
            Note(""), Note("beta"), Note("Alpha"),
        ]);

        Assert.Equal(["a", "b", "C"], tree.Roots.Select(r => r.Label));
        Assert.Equal(["Apple", "mango", "zebra", ""], tree.Roots[1].Notes.Select(n => n.Title));
        Assert.Equal(["Alpha", "beta", ""], tree.Untagged.Select(n => n.Title));
    }

    [Fact]
    public void An_empty_list_gives_an_empty_tree()
    {
        var tree = TagTree.Build([]);

        Assert.Empty(tree.Roots);
        Assert.Empty(tree.Untagged);
        Assert.Equal(0, tree.AllCount);
        Assert.Equal(0, tree.SharedCount);
    }

    [Theory]
    [InlineData(" a // b ", "a/b")]
    [InlineData("///", "")]
    public void NormalizePath_joins_trimmed_segments(string tag, string expected) =>
        Assert.Equal(expected, TagTree.NormalizePath(tag));

    [Fact]
    public void NotesUnder_matches_the_folder_and_everything_below_it_ignoring_case()
    {
        var garden = Note("garden", "Home/garden");
        var beds = Note("beds", "home/garden/beds");
        var home = Note("home", "HOME");
        var other = Note("other", "garden");

        var found = TagTree.NotesUnder([garden, beds, home, other], "home");

        Assert.Equal([garden, beds, home], found);
    }

    [Fact]
    public void NotesUnder_does_not_match_a_segment_prefix()
    {
        var found = TagTree.NotesUnder([Note("a", "homework"), Note("b", "home-x"), Note("c", "home")], "home");

        Assert.Equal(["c"], found.Select(n => n.Title));
    }

    [Fact]
    public void NotesUnder_keeps_input_order_and_lists_a_note_once()
    {
        var both = Note("both", "a/x", "a/y");
        var first = Note("first", "a");
        var last = Note("last", "A/z");

        var found = TagTree.NotesUnder([first, both, last], "a");

        Assert.Equal([first, both, last], found);
    }

    [Fact]
    public void NotesUnder_includes_shared_notes()
    {
        var shared = SharedNote("shared", "work/plans");

        var found = TagTree.NotesUnder([Note("mine", "play"), shared], "work");

        Assert.Equal([shared], found);
    }

    [Theory]
    [InlineData("")]
    [InlineData("//")]
    public void NotesUnder_with_an_empty_path_is_empty(string path) =>
        Assert.Empty(TagTree.NotesUnder([Note("a", "x"), Note("b")], path));

    [Fact]
    public void NotesUnder_count_equals_every_folders_Count()
    {
        var notes = new List<NoteSummary>
        {
            Note("1", "home/garden", "home/garden/beds"),
            Note("2", "Home/Garden"),
            Note("3", "home"),
            Note("4", "work/plans/q1", "work"),
            SharedNote("5", "WORK/plans"),
            Note("6", "/", "  "),
            Note("7"),
            Note("8", "a/ b /c", "a/b"),
        };
        var tree = TagTree.Build(notes);

        var visited = 0;
        void Walk(IReadOnlyList<TagTreeNode> nodes)
        {
            foreach (var node in nodes)
            {
                visited++;
                Assert.Equal(node.Count, TagTree.NotesUnder(notes, node.Path).Count);
                Walk(node.Children);
            }
        }

        Walk(tree.Roots);

        Assert.True(visited > 5);
    }

    [Fact]
    public void UntaggedNotes_keeps_input_order_and_equals_Build_Untagged()
    {
        var notes = new List<NoteSummary>
        {
            Note("z"), Note("tagged", "a"), Note("slash", "/"), Note("blank", " ", "//"), Note("b"),
        };

        var untagged = TagTree.UntaggedNotes(notes);

        Assert.Equal(["z", "slash", "blank", "b"], untagged.Select(n => n.Title));
        Assert.Equal(
            TagTree.Build(notes).Untagged.Select(n => n.Id).Order(),
            untagged.Select(n => n.Id).Order());
    }

    [Fact]
    public void Find_returns_the_folder_ignoring_case_and_extra_slashes()
    {
        var tree = TagTree.Build([Note("a", "home/garden"), Note("b", "home/Garden"), Note("c", "home/garden")]);

        var node = TagTree.Find(tree, "HOME//Garden ");

        Assert.NotNull(node);
        Assert.Equal("home/garden", node.Path);
    }

    [Theory]
    [InlineData("")]
    [InlineData("//")]
    [InlineData("nope")]
    [InlineData("home/nope")]
    [InlineData("home/garden/nope")]
    public void Find_returns_null_for_an_unknown_or_empty_path(string path)
    {
        var tree = TagTree.Build([Note("a", "home/garden")]);

        Assert.Null(TagTree.Find(tree, path));
    }
}
