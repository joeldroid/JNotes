namespace JNotes.Client.Layout;

/// <summary>A tab as the strip shows it.</summary>
/// <param name="Selected">The URL shows this tab.</param>
/// <param name="Remembered">The active note tab while a page that isn't a note is shown.</param>
/// <param name="IsPage">The page tab, which every page that isn't a note shares.</param>
/// <param name="Closable">Has a close button.</param>
public sealed record NoteTabView(
    string Key, string Href, string Label, bool Selected, bool Remembered, bool Missing, bool IsDraft, bool IsPage, bool Closable);

/// <summary>A tab's close button was pressed. <paramref name="ViaKeyboard"/>: it was Enter or Space, not a pointer.</summary>
public sealed record TabCloseRequest(string Key, bool ViaKeyboard);

/// <summary>The outcome of closing a tab.</summary>
/// <param name="Changed">A tab was removed.</param>
/// <param name="NavigateTo">Where to go, when the closed tab was the one shown.</param>
public sealed record TabCloseResult(bool Changed, string? NavigateTo);

/// <summary>
/// The open note tabs: one per note, plus at most one for the unsaved draft, which exists only while on its URL. The URL
/// is the source of truth (<see cref="NavigatedTo"/>). A new tab always goes at the right end and no tab ever moves, so
/// from left to right is from oldest to newest, also after a restore. A new tab can close old ones: beyond
/// <see cref="MaxTabs"/>, or when the caller says how many fit in the strip.
/// Pages that aren't notes share one page tab. It is not one of the note tabs: it is always first, is never closed for
/// room and doesn't count toward <see cref="MaxTabs"/>. No Blazor or JavaScript here, so the rules can be unit-tested.
/// </summary>
public sealed class NoteTabs
{
    public const int MaxTabs = 20;
    public const string PageTabKey = "page";

    private readonly List<Tab> _tabs = [];
    // Titles from the note lists seen so far (SetAvailableNotes), for tabs opened between two of them.
    private readonly Dictionary<Guid, string> _treeTitles = [];
    // The tab a plain click replaces. It stays set while a page that isn't a note is shown.
    private Tab? _active;
    private Tab? _activeBeforeDraft;
    // The note page the URL shows; null on any other page.
    private NoteRoute? _route;
    // Set by Restore: the first list of notes drops the restored tabs it doesn't contain.
    private bool _pruneRestored;
    // A tab a navigation added, until FitNewTab has made room for it.
    private Tab? _newTab;
    // The page tab: whether it is there, and the last page that isn't a note it has shown (PageTabRoute).
    private bool _pageTabOpen;
    private string _pageUrl = "/";

    /// <summary>The number of note tabs, the draft included; the page tab isn't one.</summary>
    public int Count => _tabs.Count;

    public bool PageTabOpen => _pageTabOpen;

    /// <summary>The strip has no tab at all.</summary>
    public bool IsEmpty => !_pageTabOpen && _tabs.Count == 0;

    /// <summary>What is stored of the page tab: null when it is closed.</summary>
    public string? StoredPagePath => _pageTabOpen ? PageTabRoute.StorablePath(_pageUrl) : null;

    /// <summary>A navigation has added a tab that <see cref="FitNewTab"/> hasn't seen.</summary>
    public bool HasNewTab => _newTab is not null;

    public void Restore(IReadOnlyList<WorkspaceTab> tabs, Guid? active, string? pagePath = null)
    {
        _tabs.Clear();
        _tabs.AddRange(tabs.Select(tab => new Tab(tab.NoteId) { Edit = tab.Edit, Restored = true }));
        _active = active is { } id ? Find(id) : null;
        _activeBeforeDraft = null;
        _route = null;
        _newTab = null;
        _pageTabOpen = pagePath is not null;
        _pageUrl = pagePath ?? "/";
        _pruneRestored = true;
    }

    /// <summary>Brings the tabs in step with the URL (<c>null</c>: not a note page). True if what is stored changed.</summary>
    /// <param name="pageUrl">The page tab's new URL, used when this is not a note page.</param>
    public bool NavigatedTo(NoteRoute? route, string pageUrl = "/") => Changes(() =>
    {
        _route = route;
        if (route is null)
        {
            // Opens it if it was closed. It is not a "new tab": no note tab is ever closed to make room for it.
            _pageTabOpen = true;
            _pageUrl = pageUrl;
        }

        if (route is { NoteId: null })
        {
            ShowDraft();
            return;
        }

        if (route is { NoteId: { } noteId })
        {
            ShowNote(noteId, route.Edit);
        }

        RemoveDraft();
    });

    public bool IsOpen(Guid noteId) => Find(noteId) is not null;

    /// <summary>Opens a note in a new tab without showing it. True if anything changed.</summary>
    /// <param name="capacity">How many tabs fit in the strip; <c>null</c> if unknown.</param>
    public bool OpenInBackground(Guid noteId, bool edit, string? titleHint, int? capacity = null)
    {
        if (noteId == Guid.Empty)
        {
            return false;
        }

        if (Find(noteId) is { } existing)
        {
            var wasMissing = existing.Missing;
            existing.Missing = false;
            return wasMissing;
        }

        var tab = NewTab(noteId);
        tab.Edit = edit;
        tab.HintTitle = string.IsNullOrWhiteSpace(titleHint) ? null : titleHint;
        _tabs.Add(tab);
        Evict(tab, Limit(capacity));
        return true;
    }

    /// <summary>
    /// Makes room for the tab a navigation added (the draft, or a note when no tab was active), once the strip can be
    /// measured. Does nothing if that tab has gone again. True if any tab closed.
    /// </summary>
    /// <param name="capacity">How many tabs fit in the strip; <c>null</c> if unknown, which closes nothing.</param>
    public bool FitNewTab(int? capacity)
    {
        var tab = _newTab;
        _newTab = null;
        return tab is not null && capacity is not null && _tabs.Contains(tab) && Evict(tab, Limit(capacity));
    }

    /// <summary>
    /// A tab's close button. The shown draft is not removed here: leaving it asks "Discard this new note?" first, and
    /// <see cref="NavigatedTo"/> removes it if the navigation goes ahead.
    /// </summary>
    public TabCloseResult Close(string tabKey)
    {
        if (tabKey == PageTabKey)
        {
            return ClosePageTab();
        }

        var index = _tabs.FindIndex(tab => tab.Key == tabKey);
        if (index < 0)
        {
            return new TabCloseResult(false, null);
        }

        var tab = _tabs[index];
        var shown = IsShown(tab);
        // The page tab is the last neighbour on the left.
        var target = shown ? Neighbour(index)?.Href ?? (_pageTabOpen ? _pageUrl : "/") : null;
        if (shown && tab.IsDraft)
        {
            return new TabCloseResult(false, target);
        }

        RemoveAt(index);
        return new TabCloseResult(true, target);
    }

    /// <summary>Drops a note's tab (trashed, or left) without navigating.</summary>
    public bool Remove(Guid noteId)
    {
        var index = _tabs.FindIndex(tab => tab.NoteId == noteId);
        if (index < 0)
        {
            return false;
        }

        RemoveAt(index);
        return true;
    }

    /// <summary>The title the note page reports, which wins over every other source. True if the label changed.</summary>
    public bool SetTitle(Guid noteId, string title)
    {
        if (Find(noteId) is not { } tab)
        {
            return false;
        }

        var before = tab.Label;
        tab.PageTitle = title;
        return tab.Label != before;
    }

    public bool MarkMissing(Guid noteId)
    {
        if (Find(noteId) is not { Missing: false } tab)
        {
            return false;
        }

        tab.Missing = true;
        return true;
    }

    /// <summary>
    /// Every note the user can see, from the sidebar's tree. Tabs of other notes are marked missing; the first list after
    /// <see cref="Restore"/> drops the restored ones instead, except the one shown. True if what is stored changed.
    /// </summary>
    public bool SetAvailableNotes(IReadOnlyList<NoteSummary> notes) => Changes(() =>
    {
        var available = new HashSet<Guid>();
        foreach (var note in notes)
        {
            available.Add(note.Id);
            _treeTitles[note.Id] = note.Title;
        }

        foreach (var tab in _tabs)
        {
            if (tab.NoteId is not { } id)
            {
                continue;
            }

            // A note that has gone keeps the title it was last listed under.
            tab.TreeTitle = _treeTitles.GetValueOrDefault(id);
            tab.Missing = !available.Contains(id);
        }

        if (!_pruneRestored)
        {
            return;
        }

        _pruneRestored = false;
        for (var i = _tabs.Count - 1; i >= 0; i--)
        {
            if (_tabs[i] is { Restored: true, Missing: true } tab && !IsShown(tab))
            {
                RemoveAt(i);
            }
        }
    });

    public IReadOnlyList<NoteTabView> Views()
    {
        var views = new List<NoteTabView>(_tabs.Count + 1);
        if (_pageTabOpen)
        {
            // Alone it can't be closed: wherever that led would only open it again.
            views.Add(new NoteTabView(
                PageTabKey, _pageUrl, PageTabRoute.Title(_pageUrl), Selected: _route is null, Remembered: false,
                Missing: false, IsDraft: false, IsPage: true, Closable: _tabs.Count > 0));
        }

        views.AddRange(_tabs.Select(tab => new NoteTabView(
            tab.Key, tab.Href, tab.Label, IsShown(tab), _route is null && tab == _active, tab.Missing, tab.IsDraft,
            IsPage: false, Closable: true)));
        return views;
    }

    /// <summary>What is stored: the draft never is, and while it is active the tab it was opened from stands in.</summary>
    public (IReadOnlyList<WorkspaceTab> Tabs, Guid? Active) ToStorage()
    {
        var tabs = _tabs.Where(tab => !tab.IsDraft).Select(tab => new WorkspaceTab(tab.NoteId!.Value, tab.Edit)).ToList();
        var active = _active is { IsDraft: true } ? _activeBeforeDraft : _active;
        return (tabs, active?.NoteId);
    }

    // Closing the shown page tab goes to the note tab it remembers, else the first.
    private TabCloseResult ClosePageTab()
    {
        if (!_pageTabOpen || _tabs.Count == 0)
        {
            return new TabCloseResult(false, null);
        }

        var shown = _route is null;
        _pageTabOpen = false;
        return new TabCloseResult(true, shown ? (_active ?? _tabs[0]).Href : null);
    }

    private void ShowNote(Guid noteId, bool edit)
    {
        var tab = Find(noteId);
        if (tab is null)
        {
            // Replaces the active tab; a draft too, which is how Save turns it into the note in place.
            tab = NewTab(noteId);
            if (_active is null)
            {
                _tabs.Add(tab);
                _newTab = tab;
            }
            else
            {
                _tabs[_tabs.IndexOf(_active)] = tab;
            }
        }

        tab.Edit = edit;
        tab.Missing = false;
        _active = tab;
        Evict(tab, MaxTabs);
    }

    private void ShowDraft()
    {
        var draft = _tabs.Find(tab => tab.IsDraft);
        if (draft is null)
        {
            draft = new Tab(null) { Edit = true };
            _activeBeforeDraft = _active;
            _tabs.Add(draft);
            _newTab = draft;
        }

        _active = draft;
        Evict(draft, MaxTabs);
    }

    private void RemoveDraft()
    {
        if (_tabs.Find(tab => tab.IsDraft) is { } draft)
        {
            _tabs.Remove(draft);
            if (_active == draft)
            {
                _active = _activeBeforeDraft;
            }
        }

        _activeBeforeDraft = null;
    }

    private void RemoveAt(int index)
    {
        var tab = _tabs[index];
        var neighbour = Neighbour(index);
        _tabs.RemoveAt(index);
        if (_active == tab)
        {
            _active = neighbour;
        }

        if (_activeBeforeDraft == tab)
        {
            _activeBeforeDraft = null;
        }
    }

    // The tab to the right, else the one to the left.
    private Tab? Neighbour(int index) =>
        index + 1 < _tabs.Count ? _tabs[index + 1] : index > 0 ? _tabs[index - 1] : null;

    // The page tab takes one of the slots that fit in the strip, but none of MaxTabs.
    private int Limit(int? capacity) =>
        capacity is { } fits ? Math.Min(Math.Max(fits - (_pageTabOpen ? 1 : 0), 0), MaxTabs) : MaxTabs;

    // Over the limit, the leftmost tabs go, which are the ones opened longest ago: never the one just opened, the active
    // one, or the draft and the tab behind it. If only those are left, they stay. True if any went.
    private bool Evict(Tab opened, int limit)
    {
        var evicted = false;
        while (_tabs.Count > limit
            && _tabs.Find(tab => tab != opened && tab != _active && tab != _activeBeforeDraft && !tab.IsDraft) is { } leftmost)
        {
            _tabs.Remove(leftmost);
            evicted = true;
        }

        return evicted;
    }

    private bool Changes(Action change)
    {
        var before = ToStorage();
        var pageBefore = StoredPagePath;
        change();
        var after = ToStorage();
        return before.Active != after.Active || !before.Tabs.SequenceEqual(after.Tabs) || pageBefore != StoredPagePath;
    }

    private Tab NewTab(Guid noteId) => new(noteId) { TreeTitle = _treeTitles.GetValueOrDefault(noteId) };

    private Tab? Find(Guid noteId) => _tabs.Find(tab => tab.NoteId == noteId);

    private bool IsShown(Tab tab) => _route is not null && tab.NoteId == _route.NoteId;

    private sealed class Tab(Guid? noteId)
    {
        public Guid? NoteId => noteId;

        public bool IsDraft => noteId is null;

        public bool Edit { get; set; }

        public bool Missing { get; set; }

        public bool Restored { get; init; }

        // The label's sources, best first: the note page, the sidebar's tree, the link a background tab was opened from.
        public string? PageTitle { get; set; }

        public string? TreeTitle { get; set; }

        public string? HintTitle { get; set; }

        public string Key => noteId?.ToString("N") ?? "new";

        public string Href => noteId is not { } id ? "/notes/new" : Edit ? $"/notes/{id}/edit" : $"/notes/{id}";

        public string Label
        {
            get
            {
                if (IsDraft)
                {
                    return "New note";
                }

                if ((PageTitle ?? TreeTitle ?? HintTitle) is not { } title)
                {
                    return "…";
                }

                return string.IsNullOrWhiteSpace(title) ? "Untitled" : title;
            }
        }
    }
}
