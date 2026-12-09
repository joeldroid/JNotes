using JNotes.Client.Layout;

namespace JNotes.ApiTests;

public class NoteTabsTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private static readonly Guid C = Guid.NewGuid();
    private static readonly Guid D = Guid.NewGuid();

    private static NoteRoute Read(Guid id) => new(id, false);

    private static NoteRoute Edit(Guid id) => new(id, true);

    private static readonly NoteRoute Draft = new(null, true);

    private static string Key(Guid id) => id.ToString("N");

    // The tabs A, B, C in that order, with the given one shown.
    private static NoteTabs Three(Guid shown)
    {
        var tabs = new NoteTabs();
        tabs.NavigatedTo(Read(A));
        tabs.OpenInBackground(B, false, null);
        tabs.OpenInBackground(C, false, null);
        tabs.NavigatedTo(Read(shown));
        return tabs;
    }

    private static IEnumerable<Guid> Ids(NoteTabs tabs) => tabs.ToStorage().Tabs.Select(tab => tab.NoteId);

    private static NoteTabView View(NoteTabs tabs, Guid id) => tabs.Views().Single(view => view.Key == Key(id));

    private static NoteSummary Summary(Guid id, string title) => new(id, title, [], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    [Fact]
    public void The_first_note_is_appended()
    {
        var tabs = new NoteTabs();

        Assert.True(tabs.NavigatedTo(Read(A)));

        var view = Assert.Single(tabs.Views());
        Assert.Equal($"/notes/{A}", view.Href);
        Assert.True(view.Selected);
        Assert.False(view.Remembered);
        Assert.Equal(A, tabs.ToStorage().Active);
    }

    [Fact]
    public void A_plain_navigation_replaces_the_active_tab()
    {
        var tabs = Three(B);

        Assert.True(tabs.NavigatedTo(Read(D)));

        Assert.Equal([A, D, C], Ids(tabs));
        Assert.True(View(tabs, D).Selected);
    }

    [Fact]
    public void Navigating_to_an_open_note_activates_it_and_takes_its_mode_from_the_URL()
    {
        var tabs = Three(A);

        Assert.True(tabs.NavigatedTo(Edit(C)));

        Assert.Equal([A, B, C], Ids(tabs));
        Assert.Equal($"/notes/{C}/edit", View(tabs, C).Href);
        Assert.True(View(tabs, C).Selected);
        Assert.False(View(tabs, A).Selected);

        Assert.True(tabs.NavigatedTo(Read(C)));
        Assert.Equal($"/notes/{C}", View(tabs, C).Href);
        Assert.False(tabs.NavigatedTo(Read(C))); // nothing to store
    }

    [Fact]
    public void A_page_that_is_not_a_note_opens_the_page_tab_first_and_remembers_the_active_tab()
    {
        var tabs = Three(B);

        Assert.True(tabs.NavigatedTo(null, "/trash"));

        Assert.True(tabs.Views()[0] is { Key: "page", Href: "/trash", Label: "Trash", Selected: true, IsPage: true, Closable: true });
        Assert.Equal("page", Assert.Single(tabs.Views(), view => view.Selected).Key);
        Assert.Equal(Key(B), Assert.Single(tabs.Views(), view => view.Remembered).Key);
        Assert.Equal(B, tabs.ToStorage().Active);
        Assert.Equal("/trash", tabs.StoredPagePath);
        Assert.Equal(3, tabs.Count);
    }

    [Fact]
    public void A_plain_click_after_another_page_replaces_the_remembered_tab()
    {
        var tabs = Three(B);
        tabs.NavigatedTo(null);

        tabs.NavigatedTo(Read(D));

        Assert.Equal([A, D, C], Ids(tabs));
    }

    [Fact]
    public void A_background_tab_goes_to_the_right_end_and_is_not_shown()
    {
        var tabs = Three(A);

        Assert.True(tabs.OpenInBackground(D, true, "Hint"));

        Assert.Equal([A, B, C, D], Ids(tabs));
        Assert.True(View(tabs, A).Selected);
        Assert.False(View(tabs, D).Selected);
        Assert.Equal($"/notes/{D}/edit", View(tabs, D).Href);
        Assert.Equal("Hint", View(tabs, D).Label);
        Assert.Equal(A, tabs.ToStorage().Active);
    }

    [Fact]
    public void A_background_open_never_duplicates_a_tab()
    {
        var tabs = Three(A);

        Assert.False(tabs.OpenInBackground(C, true, null));
        Assert.False(tabs.OpenInBackground(A, true, null));
        Assert.False(tabs.OpenInBackground(Guid.Empty, false, null));

        Assert.Equal([A, B, C], Ids(tabs));
        Assert.Equal($"/notes/{C}", View(tabs, C).Href);
    }

    [Fact]
    public void A_background_tab_does_not_become_active_when_none_is()
    {
        var tabs = new NoteTabs();

        tabs.OpenInBackground(A, false, null);

        Assert.Null(tabs.ToStorage().Active);
        Assert.DoesNotContain(tabs.Views(), view => view.Selected || view.Remembered);
        tabs.NavigatedTo(Read(B));
        Assert.Equal([A, B], Ids(tabs));
    }

    [Fact]
    public void The_twenty_first_tab_closes_the_leftmost_that_is_not_active()
    {
        var ids = Enumerable.Range(0, NoteTabs.MaxTabs).Select(_ => Guid.NewGuid()).ToList();
        var tabs = new NoteTabs();
        tabs.Restore(ids.Select(id => new WorkspaceTab(id, false)).ToList(), ids[0]);
        tabs.NavigatedTo(Read(ids[0]));

        tabs.OpenInBackground(A, false, null);

        // ids[0] is further left and older, but it is the active one.
        Assert.Equal(new[] { ids[0] }.Concat(ids.Skip(2)).Append(A), Ids(tabs));
    }

    // Left to right is oldest to newest, so storing the order is enough to keep the ages.
    [Fact]
    public void The_same_tabs_are_evicted_before_and_after_a_restore()
    {
        var ids = Enumerable.Range(0, NoteTabs.MaxTabs).Select(_ => Guid.NewGuid()).ToList();
        var tabs = new NoteTabs();
        tabs.NavigatedTo(Read(ids[0]));
        foreach (var id in ids.Skip(1).Take(NoteTabs.MaxTabs - 2))
        {
            tabs.OpenInBackground(id, false, null); // all while the leftmost is active
        }

        tabs.NavigatedTo(Draft);
        tabs.NavigatedTo(Read(ids[19])); // saved: the draft's tab, at the right end
        tabs.NavigatedTo(Read(ids[1]));
        tabs.NavigatedTo(Read(A)); // takes over the second tab
        tabs.NavigatedTo(Read(ids[0]));
        var (stored, active) = tabs.ToStorage();
        var restored = new NoteTabs();
        restored.Restore(stored, active);
        restored.NavigatedTo(Read(ids[0]));

        foreach (var each in new[] { tabs, restored })
        {
            each.OpenInBackground(B, false, null);
            Assert.Equal(new[] { ids[0] }.Concat(ids.Skip(2)).Append(B), Ids(each)); // A went: second from the left
            each.OpenInBackground(C, false, null);
            Assert.Equal(new[] { ids[0] }.Concat(ids.Skip(3)).Concat([B, C]), Ids(each));
        }
    }

    [Fact]
    public void A_draft_at_the_limit_keeps_itself_and_the_tab_it_came_from()
    {
        var ids = Enumerable.Range(0, NoteTabs.MaxTabs).Select(_ => Guid.NewGuid()).ToList();
        var tabs = new NoteTabs();
        tabs.Restore(ids.Select(id => new WorkspaceTab(id, false)).ToList(), ids[0]);
        tabs.NavigatedTo(Read(ids[0]));

        tabs.NavigatedTo(Draft);

        Assert.Equal(NoteTabs.MaxTabs, tabs.Count);
        Assert.True(tabs.Views()[^1].IsDraft);
        Assert.Equal(new[] { ids[0] }.Concat(ids.Skip(2)), Ids(tabs));
        Assert.Equal(ids[0], tabs.ToStorage().Active);
    }

    // The tabs ids[0..count-1], with the first shown.
    private static (NoteTabs Tabs, List<Guid> Ids) Strip(int count)
    {
        var ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();
        var tabs = new NoteTabs();
        tabs.NavigatedTo(Read(ids[0]));
        foreach (var id in ids.Skip(1))
        {
            tabs.OpenInBackground(id, false, null);
        }

        return (tabs, ids);
    }

    [Fact]
    public void A_background_tab_that_does_not_fit_closes_as_many_of_the_leftmost_as_needed()
    {
        var (tabs, ids) = Strip(5);

        Assert.True(tabs.OpenInBackground(A, false, null, capacity: 6));
        Assert.Equal(6, tabs.Count); // it fits

        tabs.OpenInBackground(B, false, null, capacity: 6);
        Assert.Equal(new[] { ids[0], ids[2], ids[3], ids[4], A, B }, Ids(tabs)); // the active one, leftmost, stays

        tabs.OpenInBackground(C, false, null, capacity: 4); // the strip has narrowed since
        Assert.Equal(new[] { ids[0], A, B, C }, Ids(tabs));
        Assert.True(View(tabs, ids[0]).Selected);
    }

    [Fact]
    public void An_unknown_capacity_leaves_only_the_limit_and_a_large_one_does_not_raise_it()
    {
        var (tabs, _) = Strip(NoteTabs.MaxTabs - 1);

        tabs.OpenInBackground(A, false, null, capacity: null);
        Assert.Equal(NoteTabs.MaxTabs, tabs.Count);

        tabs.OpenInBackground(B, false, null, capacity: 100);
        Assert.Equal(NoteTabs.MaxTabs, tabs.Count);
    }

    [Fact]
    public void Protected_tabs_stay_even_if_the_strip_overflows()
    {
        var tabs = new NoteTabs();
        tabs.NavigatedTo(Read(A));
        tabs.NavigatedTo(Draft);

        tabs.OpenInBackground(B, false, null, capacity: 1);

        // The tab behind the draft, the draft and the new one.
        Assert.Equal([Key(A), "new", Key(B)], tabs.Views().Select(view => view.Key));

        tabs.OpenInBackground(C, false, null, capacity: 1); // B is no longer new
        Assert.Equal([Key(A), "new", Key(C)], tabs.Views().Select(view => view.Key));
    }

    [Fact]
    public void Opening_an_open_note_closes_nothing()
    {
        var tabs = Three(A);

        Assert.False(tabs.OpenInBackground(C, false, null, capacity: 1));

        Assert.Equal([A, B, C], Ids(tabs));
    }

    [Fact]
    public void A_new_draft_gets_room_once_the_strip_is_measured()
    {
        var (tabs, ids) = Strip(5);
        tabs.NavigatedTo(Read(ids[1]));
        tabs.NavigatedTo(Draft);
        Assert.True(tabs.HasNewTab);
        Assert.Equal(6, tabs.Count); // not before

        Assert.True(tabs.FitNewTab(4));

        Assert.False(tabs.HasNewTab);
        Assert.Equal([Key(ids[1]), Key(ids[3]), Key(ids[4]), "new"], tabs.Views().Select(view => view.Key));
        Assert.Equal(ids[1], tabs.ToStorage().Active);
    }

    [Fact]
    public void A_note_appended_when_no_tab_is_active_gets_room()
    {
        var tabs = new NoteTabs();
        tabs.Restore([new(A, false), new(B, false), new(C, false)], null);

        tabs.NavigatedTo(Read(D));
        Assert.True(tabs.FitNewTab(2));

        Assert.Equal([C, D], Ids(tabs));
        Assert.True(View(tabs, D).Selected);
    }

    [Fact]
    public void Restoring_replacing_and_activating_are_not_new_tabs()
    {
        var tabs = new NoteTabs();
        tabs.Restore([new(A, false), new(B, false), new(C, false)], A);
        tabs.NavigatedTo(Read(A));
        tabs.NavigatedTo(Read(B));
        tabs.NavigatedTo(Read(D));
        tabs.NavigatedTo(null);

        Assert.False(tabs.HasNewTab);
        Assert.False(tabs.FitNewTab(1));
        Assert.Equal([A, D, C], Ids(tabs));
    }

    [Fact]
    public void A_new_tab_is_fitted_once_and_only_while_it_is_there()
    {
        var gone = Three(A);
        gone.NavigatedTo(Draft);
        gone.NavigatedTo(Read(B)); // the draft went before the strip was measured
        Assert.False(gone.FitNewTab(1));
        Assert.Equal([A, B, C], Ids(gone));

        var unmeasured = Three(A);
        unmeasured.NavigatedTo(Draft);
        Assert.False(unmeasured.FitNewTab(null));
        Assert.False(unmeasured.FitNewTab(1));
        Assert.Equal(4, unmeasured.Count);
    }

    [Fact]
    public void A_draft_goes_to_the_right_end_and_is_never_stored()
    {
        var tabs = Three(A);

        Assert.False(tabs.NavigatedTo(Draft));
        tabs.NavigatedTo(Draft); // New note again: still one

        Assert.Equal([Key(A), Key(B), Key(C), "new"], tabs.Views().Select(view => view.Key));
        var draft = tabs.Views()[^1];
        Assert.True(draft is { IsDraft: true, Selected: true, Label: "New note", Href: "/notes/new" });
        Assert.Equal([A, B, C], Ids(tabs));
        Assert.Equal(A, tabs.ToStorage().Active);
    }

    [Fact]
    public void A_reload_on_the_draft_makes_a_new_one_at_the_right_end()
    {
        var tabs = Three(A);
        tabs.NavigatedTo(Draft);
        tabs.OpenInBackground(D, false, null); // right of the draft
        Assert.Equal([Key(A), Key(B), Key(C), "new", Key(D)], tabs.Views().Select(view => view.Key));

        var (stored, active) = tabs.ToStorage();
        var restored = new NoteTabs();
        restored.Restore(stored, active);
        restored.NavigatedTo(Draft);

        Assert.Equal(A, active);
        Assert.Equal([Key(A), Key(B), Key(C), Key(D), "new"], restored.Views().Select(view => view.Key));
        restored.NavigatedTo(null);
        Assert.Equal(Key(A), Assert.Single(restored.Views(), view => view.Remembered).Key);
    }

    [Fact]
    public void Saving_the_draft_turns_it_into_the_note_in_place()
    {
        var tabs = Three(A);
        tabs.NavigatedTo(Draft);
        var later = Guid.NewGuid();
        tabs.OpenInBackground(later, false, null);

        Assert.True(tabs.NavigatedTo(Read(D)));

        Assert.Equal([A, B, C, D, later], Ids(tabs));
        Assert.True(View(tabs, D).Selected);
        Assert.DoesNotContain(tabs.Views(), view => view.IsDraft);
    }

    [Fact]
    public void Leaving_the_draft_removes_it_and_restores_the_tab_it_came_from()
    {
        var tabs = Three(B);
        tabs.NavigatedTo(Draft);

        tabs.NavigatedTo(null);

        Assert.Equal([A, B, C], Ids(tabs));
        Assert.Equal(3, tabs.Count);
        Assert.Equal(Key(B), Assert.Single(tabs.Views(), view => view.Remembered).Key);
    }

    [Fact]
    public void Leaving_the_draft_for_an_open_note_removes_it()
    {
        var tabs = Three(B);
        tabs.NavigatedTo(Draft);

        tabs.NavigatedTo(Read(C));

        Assert.Equal(3, tabs.Count);
        Assert.True(View(tabs, C).Selected);
    }

    [Fact]
    public void Closing_the_shown_tab_goes_to_the_right_neighbour_in_its_mode()
    {
        var tabs = Three(B);
        tabs.NavigatedTo(Edit(C));
        tabs.NavigatedTo(Read(B));

        var result = tabs.Close(Key(B));

        Assert.Equal(new TabCloseResult(true, $"/notes/{C}/edit"), result);
        Assert.Equal([A, C], Ids(tabs));
        Assert.Equal(C, tabs.ToStorage().Active);
    }

    [Fact]
    public void Closing_the_shown_rightmost_tab_goes_left()
    {
        var tabs = Three(C);

        Assert.Equal(new TabCloseResult(true, $"/notes/{B}"), tabs.Close(Key(C)));
    }

    [Fact]
    public void Closing_the_last_tab_goes_to_the_list()
    {
        var tabs = new NoteTabs();
        tabs.NavigatedTo(Read(A));

        Assert.Equal(new TabCloseResult(true, "/"), tabs.Close(Key(A)));
        Assert.Equal(0, tabs.Count);
    }

    // At the right end the draft has only a left neighbour, whichever tab it was opened from.
    [Fact]
    public void Closing_the_shown_draft_only_navigates()
    {
        var tabs = Three(A);
        tabs.NavigatedTo(Draft);

        var result = tabs.Close("new");

        Assert.Equal(new TabCloseResult(false, $"/notes/{C}"), result);
        Assert.Equal(4, tabs.Count);
        tabs.NavigatedTo(Read(C)); // the navigation went ahead
        Assert.Equal([A, B, C], Ids(tabs));
        Assert.Equal(3, tabs.Count);
        Assert.True(View(tabs, C).Selected);
    }

    [Fact]
    public void Closing_the_shown_draft_goes_to_a_tab_opened_after_it()
    {
        var tabs = Three(A);
        tabs.NavigatedTo(Draft);
        tabs.OpenInBackground(D, false, null);

        Assert.Equal(new TabCloseResult(false, $"/notes/{D}"), tabs.Close("new"));
    }

    [Fact]
    public void Closing_a_tab_that_is_not_shown_does_not_navigate()
    {
        var tabs = Three(A);

        Assert.Equal(new TabCloseResult(true, null), tabs.Close(Key(C)));
        Assert.Equal([A, B], Ids(tabs));
        Assert.True(View(tabs, A).Selected);
        Assert.Equal(new TabCloseResult(false, null), tabs.Close(Key(C)));
    }

    [Fact]
    public void Closing_the_remembered_tab_remembers_its_neighbour()
    {
        var tabs = Three(B);
        tabs.NavigatedTo(null);

        Assert.Equal(new TabCloseResult(true, null), tabs.Close(Key(B)));

        Assert.True(View(tabs, C).Remembered);
    }

    [Fact]
    public void Removing_a_note_closes_its_tab()
    {
        var tabs = Three(B);

        Assert.True(tabs.Remove(B));
        Assert.False(tabs.Remove(B));

        Assert.Equal([A, C], Ids(tabs));
        Assert.DoesNotContain(tabs.Views(), view => view.Selected); // the URL still names the removed note
        tabs.NavigatedTo(null);
        Assert.True(View(tabs, C).Remembered);
    }

    [Fact]
    public void The_first_note_list_after_a_restore_drops_missing_tabs_except_the_shown_one()
    {
        var tabs = new NoteTabs();
        tabs.Restore([new(A, false), new(B, false), new(C, false)], B);
        tabs.NavigatedTo(Read(C));

        Assert.True(tabs.SetAvailableNotes([Summary(A, "Alpha")]));

        Assert.Equal([A, C], Ids(tabs));
        Assert.False(View(tabs, A).Missing);
        Assert.True(View(tabs, C).Missing);
    }

    [Fact]
    public void A_dropped_active_tab_leaves_its_neighbour_remembered()
    {
        var tabs = new NoteTabs();
        tabs.Restore([new(A, false), new(B, false), new(C, false)], B);

        Assert.True(tabs.SetAvailableNotes([Summary(A, "Alpha")]));

        Assert.Equal([A], Ids(tabs));
        Assert.Equal(A, tabs.ToStorage().Active);
    }

    [Fact]
    public void Later_note_lists_only_mark_tabs_missing()
    {
        var restored = new NoteTabs();
        restored.Restore([new(A, false), new(B, false)], A);
        restored.SetAvailableNotes([Summary(A, "Alpha"), Summary(B, "Beta")]);

        Assert.False(restored.SetAvailableNotes([Summary(A, "Alpha")]));

        Assert.Equal([A, B], Ids(restored));
        Assert.True(View(restored, B).Missing);
        Assert.Equal("Beta", View(restored, B).Label);
        restored.SetAvailableNotes([Summary(A, "Alpha"), Summary(B, "Beta")]);
        Assert.False(View(restored, B).Missing);
    }

    [Fact]
    public void The_page_title_is_preferred_over_the_tree_title_and_the_hint()
    {
        var tabs = new NoteTabs();
        tabs.OpenInBackground(A, false, "From the link");
        tabs.OpenInBackground(B, false, "  ");
        Assert.Equal("…", View(tabs, B).Label);

        tabs.SetAvailableNotes([Summary(A, "From the tree"), Summary(B, "")]);
        Assert.Equal("From the tree", View(tabs, A).Label);
        Assert.Equal("Untitled", View(tabs, B).Label);

        Assert.True(tabs.SetTitle(A, "From the page"));
        Assert.False(tabs.SetTitle(A, "From the page"));
        Assert.False(tabs.SetTitle(C, "No tab"));
        tabs.SetAvailableNotes([Summary(A, "From the tree"), Summary(B, "")]);
        Assert.Equal("From the page", View(tabs, A).Label);

        tabs.SetTitle(A, "");
        Assert.Equal("Untitled", View(tabs, A).Label);
    }

    [Fact]
    public void A_tab_opened_after_a_note_list_takes_its_title_from_it()
    {
        var tabs = new NoteTabs();
        tabs.SetAvailableNotes([Summary(A, "Alpha"), Summary(B, "Beta")]);

        tabs.OpenInBackground(A, false, "Alpha 12/6/2026 10:00");
        tabs.NavigatedTo(Read(B));

        Assert.Equal("Alpha", View(tabs, A).Label);
        Assert.Equal("Beta", View(tabs, B).Label);
    }

    [Fact]
    public void A_missing_mark_is_cleared_by_opening_the_note_again()
    {
        var tabs = Three(A);

        Assert.True(tabs.MarkMissing(B));
        Assert.False(tabs.MarkMissing(B));
        Assert.False(tabs.MarkMissing(D));
        Assert.True(View(tabs, B).Missing);
        tabs.NavigatedTo(Read(B));
        Assert.False(View(tabs, B).Missing);

        tabs.MarkMissing(C);
        Assert.True(tabs.OpenInBackground(C, false, null));
        Assert.False(View(tabs, C).Missing);
    }

    private static IEnumerable<string> Keys(NoteTabs tabs) => tabs.Views().Select(view => view.Key);

    private static NoteTabView Page(NoteTabs tabs) => Assert.Single(tabs.Views(), view => view.IsPage);

    [Fact]
    public void Navigating_between_pages_reuses_the_page_tab()
    {
        var tabs = Three(A);

        foreach (var (url, label) in new[] { ("/", "All notes"), ("/shared", "Shared with me"), ("/tags?path=a%2Fb", "a / b") })
        {
            tabs.NavigatedTo(null, url);

            Assert.Equal(url, Page(tabs).Href);
            Assert.Equal(label, Page(tabs).Label);
        }

        tabs.NavigatedTo(null, "/?q=x");

        Assert.Equal("Search", Page(tabs).Label);
        Assert.Equal("/", tabs.StoredPagePath);
    }

    [Fact]
    public void Going_to_a_note_keeps_the_page_tab_open_but_not_selected()
    {
        var tabs = Three(A);
        tabs.NavigatedTo(null, "/trash");

        tabs.NavigatedTo(Read(B));

        Assert.True(tabs.PageTabOpen);
        Assert.Equal("/trash", Page(tabs).Href);
        Assert.False(Page(tabs).Selected);
        Assert.True(View(tabs, B).Selected);
    }

    [Fact]
    public void A_closed_page_tab_reopens_first()
    {
        var tabs = Three(A);
        tabs.OpenInBackground(D, false, null);
        tabs.NavigatedTo(null, "/");
        tabs.NavigatedTo(Read(A));
        Assert.Equal(new TabCloseResult(true, null), tabs.Close(NoteTabs.PageTabKey));

        tabs.NavigatedTo(null, "/");

        Assert.Equal(["page", Key(A), Key(B), Key(C), Key(D)], Keys(tabs));
    }

    [Fact]
    public void Closing_the_shown_page_tab_goes_to_the_remembered_note_tab()
    {
        var tabs = Three(B);
        tabs.NavigatedTo(null, "/trash");

        Assert.Equal(new TabCloseResult(true, $"/notes/{B}"), tabs.Close(NoteTabs.PageTabKey));

        Assert.False(tabs.PageTabOpen);
        Assert.DoesNotContain(tabs.Views(), view => view.IsPage);
        Assert.Null(tabs.StoredPagePath);
    }

    [Fact]
    public void Closing_the_shown_page_tab_with_nothing_remembered_goes_to_the_first_note_tab()
    {
        var tabs = new NoteTabs();
        tabs.Restore([new(A, false), new(B, false)], null);
        tabs.NavigatedTo(null, "/");

        Assert.Equal(new TabCloseResult(true, $"/notes/{A}"), tabs.Close(NoteTabs.PageTabKey));
    }

    [Fact]
    public void Closing_the_page_tab_while_a_note_is_shown_does_not_navigate()
    {
        var tabs = Three(A);
        tabs.NavigatedTo(null, "/");
        tabs.NavigatedTo(Read(B));

        Assert.Equal(new TabCloseResult(true, null), tabs.Close(NoteTabs.PageTabKey));
        Assert.True(View(tabs, B).Selected);
    }

    [Fact]
    public void The_page_tab_alone_cannot_be_closed()
    {
        var tabs = new NoteTabs();
        Assert.True(tabs.IsEmpty);
        tabs.NavigatedTo(null, "/");

        Assert.False(tabs.IsEmpty);
        Assert.False(Page(tabs).Closable);
        Assert.Equal(new TabCloseResult(false, null), tabs.Close(NoteTabs.PageTabKey));
        Assert.True(tabs.PageTabOpen);
    }

    [Theory]
    [InlineData("/trash")]
    [InlineData("/?q=x")]
    public void Closing_the_last_shown_note_tab_goes_to_the_page_tab(string page)
    {
        var tabs = new NoteTabs();
        tabs.NavigatedTo(null, page);
        tabs.NavigatedTo(Read(A));

        Assert.Equal(new TabCloseResult(true, page), tabs.Close(Key(A)));
        Assert.Equal(0, tabs.Count);
    }

    [Fact]
    public void Closing_the_shown_draft_with_only_the_page_tab_left_goes_to_it()
    {
        var tabs = new NoteTabs();
        tabs.NavigatedTo(null, "/shared");
        tabs.NavigatedTo(Draft);

        Assert.Equal(new TabCloseResult(false, "/shared"), tabs.Close("new"));
    }

    [Fact]
    public void The_page_tab_takes_a_slot_of_the_capacity_but_is_never_evicted()
    {
        var ids = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToList();
        var tabs = new NoteTabs();
        tabs.NavigatedTo(null, "/");
        foreach (var id in ids.Take(5))
        {
            tabs.OpenInBackground(id, false, null, capacity: 6);
        }

        Assert.Equal(6, tabs.Views().Count);

        tabs.OpenInBackground(ids[5], false, null, capacity: 6);

        Assert.Equal(["page", .. ids.Skip(1).Select(Key)], Keys(tabs));
    }

    [Fact]
    public void The_page_tab_is_not_counted_against_the_twenty_tab_limit()
    {
        var ids = Enumerable.Range(0, NoteTabs.MaxTabs).Select(_ => Guid.NewGuid()).ToList();
        var tabs = new NoteTabs();
        tabs.Restore(ids.Select(id => new WorkspaceTab(id, false)).ToList(), ids[0], "/");
        tabs.NavigatedTo(Read(ids[0]));

        tabs.OpenInBackground(A, false, null);

        Assert.Equal(NoteTabs.MaxTabs, tabs.Count);
        Assert.Equal(NoteTabs.MaxTabs + 1, tabs.Views().Count);
    }

    [Fact]
    public void Opening_the_page_tab_is_not_a_new_tab_and_closes_nothing()
    {
        var (tabs, _) = Strip(5);
        tabs.FitNewTab(null); // the first note's tab has been seen, as in the layout

        tabs.NavigatedTo(null, "/");

        Assert.False(tabs.HasNewTab);
        Assert.False(tabs.FitNewTab(1));
        Assert.Equal(5, tabs.Count);
    }

    [Fact]
    public void A_draft_opened_from_the_page_tab_makes_room_counting_the_page_tab()
    {
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToList();
        var tabs = new NoteTabs();
        tabs.NavigatedTo(null, "/");
        foreach (var id in ids)
        {
            tabs.OpenInBackground(id, false, null);
        }

        tabs.NavigatedTo(Draft);

        Assert.True(tabs.FitNewTab(5));
        Assert.Equal(["page", Key(ids[1]), Key(ids[2]), Key(ids[3]), "new"], Keys(tabs));
    }

    [Fact]
    public void Restore_brings_back_the_page_tab()
    {
        var tabs = new NoteTabs();
        tabs.Restore([new(A, false)], A, "/trash");
        tabs.NavigatedTo(Read(A));

        Assert.Equal("/trash", Page(tabs).Href);
        Assert.False(Page(tabs).Selected);

        tabs.Restore([new(A, false)], A, null);
        tabs.NavigatedTo(Read(A));

        Assert.DoesNotContain(tabs.Views(), view => view.IsPage);
    }

    [Fact]
    public void Only_a_stored_page_change_is_a_change()
    {
        var tabs = new NoteTabs();

        Assert.True(tabs.NavigatedTo(null, "/"));
        Assert.False(tabs.NavigatedTo(null, "/"));
        Assert.False(tabs.NavigatedTo(null, "/?q=x"));
        Assert.True(tabs.NavigatedTo(null, "/trash"));
    }
}
