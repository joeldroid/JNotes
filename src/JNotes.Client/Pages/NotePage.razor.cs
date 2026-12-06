using JNotes.Client.Api;
using JNotes.Client.Components;
using JNotes.Client.Layout;
using JNotes.Client.Notes;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;

namespace JNotes.Client.Pages;

public partial class NotePage
{
    private static readonly TimeSpan ContentDebounceDelay = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan MetadataDebounceDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan OutlineDebounceDelay = TimeSpan.FromMilliseconds(300);

    private enum NoteMode
    {
        Reading,
        Source,
    }

    // null on /notes/new - the note doesn't exist yet, so the page holds an in-memory draft that is never
    // autosaved (Save creates it). The router sets the unused route parameter to null, so a reused instance
    // switches between notes and drafts correctly.
    [Parameter] public Guid? Id { get; set; }

    [CascadingParameter] private NoteTreeRefresher? TreeRefresher { get; set; }

    [CascadingParameter] private ShellOverlays? Overlays { get; set; }

    [CascadingParameter] private OpenNoteTabs? Tabs { get; set; }

    private ConfirmDialog _confirm = default!;
    private TextNoteEditor? _textEditor;
    private NoteMode _mode;
    private Note? _note;
    // How the current user relates to an existing note (null for a draft, which is always the author's own).
    private NoteAccess? _access;
    // The note the latest parameters asked for (null for a draft), which may still be loading.
    private Guid? _targetId;
    // Set once a save found the note gone or the access revoked/downgraded: every further edit and the final flush are skipped.
    private bool _accessLost;
    private bool _notFound;
    private bool _isSaving;
    private bool _isDeleting;
    private bool _hasUnsavedChanges;
    // Bumped by every edit, so a save can tell whether more was typed while it was in flight.
    private int _editVersion;
    private bool _draftSaved;
    // The draft whose create is running and still wanted. Cleared when the user discards it, while the request carries on.
    private Note? _creatingDraft;
    // Completed once the latest "Discard this new note?" question has been answered and acted on.
    private TaskCompletionSource? _leaveQuestion;
    private int _draftVersion;
    private string? _saveError;
    private string? _titleError;
    private string? _actionError;
    // The title and tags the server's index was last given, to tell when the sidebar's tag tree has changed.
    private string _savedTitle = "";
    private IReadOnlyList<string> _savedTags = [];

    // Owner only: the note's recipients, and the share dialog's state. _sharesVersion goes into each row's @key
    // (NoteSharePanel) so a <select> the server refused to change is rebuilt from the model.
    private IReadOnlyList<NoteShareEntry> _shares = [];
    private bool _shareOpen;
    private bool _sharesBusy;
    private int _sharesVersion;
    private string? _shareError;

    // Content and metadata autosave debounce independently (typing in the body shouldn't wait on
    // title/tags edits or vice versa), but both ultimately write the same file, so the actual save
    // execution is serialized through one gate rather than risking two overlapping writes.
    // The gate is never disposed: a note load or a save can still hold it, or be waiting for it, after DisposeAsync.
    private readonly AutosaveDebouncer _contentDebouncer;
    private readonly AutosaveDebouncer _metadataDebouncer;
    private readonly SemaphoreSlim _saveGate = new(1, 1);

    // Bumped (under _saveGate) whenever the page swaps to a different note or a fresh draft; see SwapNoteAsync.
    private int _noteGeneration;
    // The swaps running or waiting for the gate.
    private int _pendingSwaps;

    // The outline. While typing it is recomputed after a pause; see CurrentHeadings.
    private readonly AutosaveDebouncer _outlineDebouncer;
    private IReadOnlyList<MarkdownHeading> _headings = [];
    private Note? _headingsNote;
    private string? _headingsBody;

    private string? _countedBody;
    private int _wordCount;

    private IJSObjectReference? _lifecycleModule;
    // Names this page's listeners in editor-lifecycle.js, for detach.
    private readonly string _lifecycleKey = Guid.NewGuid().ToString("N");
    private IJSObjectReference? _outlineModule;
    private DotNetObjectReference<NotePage>? _selfReference;
    private bool _disposed;

    public NotePage()
    {
        _contentDebouncer = new AutosaveDebouncer(ContentDebounceDelay, () => SaveNowAsync(NoteSaveScope.ContentOnly));
        _metadataDebouncer = new AutosaveDebouncer(MetadataDebounceDelay, () => SaveNowAsync(NoteSaveScope.Metadata));
        _outlineDebouncer = new AutosaveDebouncer(OutlineDebounceDelay, () => InvokeAsync(() =>
        {
            RefreshHeadings();
            StateHasChanged();
        }));
    }

    private bool IsNew => Id is null;

    // What the markup shows is decided by the note on screen, which lags the route while another note is loading.
    private bool IsDraft => _note is { } note && note.Id == Guid.Empty;

    // The note on screen is about to be replaced (another one is loading, or this draft is being created), so anything
    // typed into it now would be lost: the editor is made inert and the draft can't be saved (again).
    private bool IsBeingReplaced => _pendingSwaps > 0 || (IsDraft && (ReferenceEquals(_creatingDraft, _note) || _draftSaved));

    // The browser's "Leave site?" prompt: a draft with content, or an existing note with edits still in a debounce window or in flight.
    private bool ConfirmExternal => HasDraftContent || (!IsNew && !_accessLost && (_hasUnsavedChanges || _isSaving));

    // Drafts, and notes the user owns. False for a recipient.
    private bool IsOwner => IsNew || _access is null || _access.IsOwner;

    private bool CanEditBody => IsDraft || _access?.CanEditBody == true;

    // Someone else's note reads its uploaded images through the note-scoped route.
    private Guid? ImagesNoteId => _access is { IsOwner: false } ? _note?.Id : null;

    // An Edit recipient's pasted images go to the owner's folder through INoteService; owners use the editor's own IImageService path.
    private Func<Stream, CancellationToken, Task<string>>? SharedImageSaver =>
        IsOwner || _note is null ? null : (stream, ct) => NoteService.SaveImageAsync(_note.Id, stream, ct);

    // Only a draft with something in it is worth a "discard?" prompt; an untouched empty one isn't.
    private bool HasDraftContent =>
        IsNew && !_draftSaved && _note is not null
        && (!string.IsNullOrWhiteSpace(_note.Title)
            || _note.Tags.Count > 0
            || !string.IsNullOrWhiteSpace(_note.Body));

    private string PageTitleText => _note?.Title is { Length: > 0 } title ? title : IsNew ? "New note" : "Note";

    private string DisplayTitle => string.IsNullOrWhiteSpace(_note?.Title) ? "Untitled note" : _note.Title;

    // The first tag's folders, as plain text in front of the title.
    private string CrumbFolders =>
        string.Concat(TagTree.PathSegments(_note?.Tags.FirstOrDefault() ?? "").Select(segment => segment + " / "));

    private string ModeToggleLabel => _mode == NoteMode.Reading ? "Edit" : "Read";

    private string ModeToggleTitle => $"{ModeToggleLabel} (Ctrl/Cmd+E)";

    private IconName ModeToggleIcon => _mode == NoteMode.Reading ? IconName.Pencil : IconName.BookOpen;

    private string? AccessText => IsDraft || _access is null ? null
        : _access.IsOwner ? "You own this note"
        : $"Shared by {_access.OwnerDisplayName} · {(_access.Level == NoteAccessLevel.Edit ? "Can edit" : "View only")}";

    // Shown in the status bar and nowhere else (the UI tests wait for these strings).
    private string SaveStatusText =>
        _isSaving ? "Saving…"
        : IsDraft ? "Not saved yet"
        : _hasUnsavedChanges ? "Unsaved changes"
        : _mode == NoteMode.Reading ? "Reading"
        : "All changes saved";

    private string WordCountText
    {
        get
        {
            var body = _note?.Body ?? "";
            if (!ReferenceEquals(body, _countedBody))
            {
                _countedBody = body;
                _wordCount = NoteText.CountWords(body);
            }

            return _wordCount == 1 ? "1 word" : $"{_wordCount} words";
        }
    }

    private string FormatTime(DateTimeOffset time) => TimeZoneProvider.ToAppTimeZone(time).DateTime.ToString("g");

    protected override void OnInitialized() => NavigationManager.LocationChanged += OnLocationChanged;

    // The browser can't await a flush while a tab closes, but it does fire visibilitychange (tab switch, minimise,
    // mobile app switch, and usually just before unload), so edits still in a debounce window are saved then. The same
    // module listens for Ctrl/Cmd+E.
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            return;
        }

        var module = await JSRuntime.InvokeAsync<IJSObjectReference>("import", "./js/editor-lifecycle.js");
        if (_disposed)
        {
            // Disposed while the import was in flight: DisposeAsync saw no module, so nothing else will release this one.
            await module.DisposeAsync();
            return;
        }

        _lifecycleModule = module;
        _selfReference = DotNetObjectReference.Create(this);
        await module.InvokeVoidAsync("attach", _lifecycleKey, _selfReference);
    }

    [JSInvokable]
    public async Task FlushPendingAsync()
    {
        if (IsNew || _accessLost || !_hasUnsavedChanges)
        {
            return;
        }

        _contentDebouncer.Cancel();
        _metadataDebouncer.Cancel();
        await SaveNowAsync(NoteSaveScope.Metadata);
    }

    [JSInvokable]
    public Task ToggleModeFromShortcutAsync() => InvokeAsync(() =>
    {
        // The listener lives on while DisposeAsync's final save runs; toggling then would navigate back to the note.
        if (_disposed)
        {
            return;
        }

        ToggleMode();
        StateHasChanged();
    });

    /// <summary>
    /// A draft flips in place (it has no reading route). A saved note navigates between its two routes, and
    /// <see cref="OnLocationChanged"/> follows. Someone who can only read the note can't leave Reading.
    /// </summary>
    private void ToggleMode()
    {
        if (_note is not { } note || _notFound)
        {
            return;
        }

        if (IsNew)
        {
            if (IsDraft)
            {
                _mode = _mode == NoteMode.Reading ? NoteMode.Source : NoteMode.Reading;
            }

            return;
        }

        if (note.Id == Id && _access?.CanEditBody == true)
        {
            NavigationManager.NavigateTo(_mode == NoteMode.Reading ? $"/notes/{note.Id}/edit" : $"/notes/{note.Id}");
        }
    }

    private NoteMode ModeFromUri()
    {
        var path = RelativePath(NavigationManager.Uri);
        return string.Equals(path, "notes/new", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/edit", StringComparison.OrdinalIgnoreCase)
                ? NoteMode.Source
                : NoteMode.Reading;
    }

    // /notes/{id} <-> /notes/{id}/edit changes no parameter, so OnParametersSetAsync may not run. This only ever sets
    // the mode: loading is the parameters' job.
    private void OnLocationChanged(object? sender, LocationChangedEventArgs e) => _ = InvokeAsync(() =>
    {
        if (_disposed)
        {
            return;
        }

        _mode = ModeFromUri();
        EnforceAccessOnMode();
        StateHasChanged();
    });

    // A Read recipient is kept in Reading (replacing the URL, so Back doesn't bounce them here again).
    private void EnforceAccessOnMode()
    {
        if (_note is not { } note || _access is not { CanEditBody: false })
        {
            return;
        }

        // Compared with the URL, because while another note is loading the access here is still the previous one's.
        if (IsRoute(NavigationManager.Uri, $"notes/{note.Id}/edit"))
        {
            _mode = NoteMode.Reading;
            NavigationManager.NavigateTo($"/notes/{note.Id}", replace: true);
        }
        else if (IsRoute(NavigationManager.Uri, $"notes/{note.Id}"))
        {
            _mode = NoteMode.Reading;
        }
    }

    protected override async Task OnParametersSetAsync()
    {
        _mode = ModeFromUri();

        // The same note on its other route: only the mode changed. Reloading would drop edits still in a debounce window.
        if (!IsNew && Id == _targetId && !_notFound)
        {
            EnforceAccessOnMode();
            return;
        }

        // Read before the resets below: a loaded note with edits still sitting in a debounce window, about to be
        // replaced by a new draft or by another note (the instance is reused between note routes, so only the
        // parameters change).
        var unsavedNote = _note is { } current && current.Id != Guid.Empty && !_accessLost && _hasUnsavedChanges ? current : null;
        var id = _targetId = Id;

        _notFound = false;
        _saveError = null;
        _titleError = null;
        _actionError = null;
        _accessLost = false;
        _isDeleting = false;
        _shareOpen = false;
        _sharesBusy = false;
        _shareError = null;
        _shares = [];
        _outlineDebouncer.Cancel();

        if (id is not { } noteId)
        {
            _access = null;

            // Built here rather than in OnInitializedAsync: /notes/{id} -> /notes/new
            // reuses this instance and only the parameters change.
            await SwapNoteAsync(unsavedNote, () =>
            {
                ResetDraft();
                return Task.CompletedTask;
            });
            return;
        }

        await SwapNoteAsync(unsavedNote, () => LoadNoteAsync(noteId));
    }

    /// <summary>
    /// Replaces the note this page shows (a new draft, or another note on a reused instance). The outgoing note's
    /// pending debounces would otherwise fire against whatever replaces it (a draft: NoteNotFoundException ->
    /// _accessLost; another note: a stale save of its unchanged body), and its last edit would be lost. So: cancel
    /// them, flush that note under the save gate (same best-effort Metadata flush as DisposeAsync), and swap while
    /// still holding the gate. <c>_noteGeneration</c> makes a save that was already queued behind the gate for the
    /// outgoing note skip itself instead of running against the replacement. The outgoing note stays on screen until
    /// then, but takes no more typing (<see cref="IsBeingReplaced"/>).
    /// </summary>
    private async Task SwapNoteAsync(Note? unsavedNote, Func<Task> swap)
    {
        _contentDebouncer.Cancel();
        _metadataDebouncer.Cancel();
        _pendingSwaps++;
        await _saveGate.WaitAsync();
        try
        {
            if (unsavedNote is not null)
            {
                try
                {
                    await NoteService.AutosaveAsync(unsavedNote, NoteSaveScope.Metadata);
                    RefreshTreeIfMetadataChanged(unsavedNote.Title, unsavedNote.Tags);
                }
                catch
                {
                    // Best-effort, as in DisposeAsync: the user is already leaving this note.
                }
            }

            _noteGeneration++;
            _hasUnsavedChanges = false;
            await swap();
        }
        finally
        {
            _pendingSwaps--;
            _saveGate.Release();
        }
    }

    private async Task LoadNoteAsync(Guid id)
    {
        try
        {
            var result = await NoteService.GetWithAccessAsync(id);
            var shares = result.Access.IsOwner ? await SharingService.ListSharesAsync(id) : [];

            // Left the page, or asked for something else, while this was loading: there is nothing to show it in, and
            // EnforceAccessOnMode must not navigate on its behalf.
            if (IsSuperseded(id))
            {
                return;
            }

            _note = result.Note;
            _access = result.Access;
            _shares = shares;
            _savedTitle = _note.Title;
            _savedTags = _note.Tags;
            _hasUnsavedChanges = false;
            _notFound = false;
            Tabs?.ReportTitle(_note.Id, _note.Title);
            EnforceAccessOnMode();
        }
        catch (Exception) when (IsSuperseded(id))
        {
            // As above: a load nobody is waiting for any more must not take the app down.
        }
        catch (NoteNotFoundException)
        {
            _notFound = true;
            Tabs?.ReportMissing(id);
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            // Session lost: the unauthorized handler is already sending the browser to /login; stay in the loading state.
        }
    }

    private bool IsSuperseded(Guid id) => _disposed || _targetId != id;

    private void OnContentEdited()
    {
        _outlineDebouncer.Trigger();
        if (_accessLost)
        {
            return;
        }

        _editVersion++;
        _hasUnsavedChanges = true;
        if (!IsNew)
        {
            _contentDebouncer.Trigger();
        }
    }

    private void OnMetadataEdited()
    {
        if (_accessLost)
        {
            return;
        }

        _editVersion++;
        _hasUnsavedChanges = true;
        _titleError = null;
        if (!IsNew)
        {
            _metadataDebouncer.Trigger();
            if (_note is not null)
            {
                Tabs?.ReportTitle(_note.Id, _note.Title);
            }
        }
    }

    private void OnTagsChanged(IReadOnlyList<string> tags)
    {
        // Pushed into _note.Tags immediately (not just at save time) — a content-only autosave firing
        // while a tag edit is mid-debounce still writes *some* current snapshot of Tags to the file (the
        // file format has no partial write), so it should be the freshest one, not whatever was last
        // actually saved.
        _note!.Tags = tags;
        OnMetadataEdited();
    }

    // The page owns the INoteService call (resolved from its first lifecycle method, see the
    // ICurrentUserContext gotcha); TagInput only receives this delegate.
    private Task<IReadOnlyList<string>> SuggestTagsAsync(string? term, IReadOnlyCollection<string> exclude, CancellationToken ct) =>
        NoteService.SuggestTagsAsync(term, exclude, 10, ct);

    /// <summary>
    /// The single path every autosave of an existing note — either scope — goes through, so the
    /// in-flight/error/dirty status shown in the UI is always accurate regardless of which timer
    /// fired. Safe to call from a debounce's background continuation: <c>InvokeAsync</c> is a
    /// no-op wrapper when already on the right synchronization context. Never reached for a new
    /// note: its debouncers are never triggered.
    /// </summary>
    private async Task SaveNowAsync(NoteSaveScope scope)
    {
        if (_note is null || _accessLost)
        {
            return;
        }

        var generation = _noteGeneration;
        _isSaving = true;
        await InvokeAsync(StateHasChanged);

        await _saveGate.WaitAsync();
        try
        {
            // A save queued behind a note swap in OnParametersSetAsync (SwapNoteAsync already flushed the outgoing
            // note): it must not run against the replacement, and nothing exists to save for a draft.
            if (generation != _noteGeneration || _note is null || _note.Id == Guid.Empty)
            {
                return;
            }

            // What this save sends; the user may change either while it is in flight.
            var title = _note.Title;
            var tags = _note.Tags;
            var editVersion = _editVersion;
            var saved = await NoteService.AutosaveAsync(_note, scope);
            if (scope == NoteSaveScope.Metadata)
            {
                RefreshTreeIfMetadataChanged(title, tags);
            }

            // The save response is always a new instance (it came over HTTP), and the user may have kept typing while it
            // was in flight, so never copy the body back. The owner adopts only UpdatedAt; an Edit recipient's response
            // is the owner's file with just the body merged in, so they also adopt the owner's current title/tags (a
            // concurrent rename or auto-tag), which they can't edit themselves.
            if (_access is { IsOwner: false })
            {
                _note.Title = saved.Title;
                _note.Tags = saved.Tags;
                Tabs?.ReportTitle(_note.Id, saved.Title);
            }

            _note.UpdatedAt = saved.UpdatedAt;

            // Newer typing keeps the page dirty, so SwapNoteAsync/DisposeAsync still flush it, and its own debounce is
            // already pending.
            if (_editVersion == editVersion)
            {
                _hasUnsavedChanges = false;
            }

            _saveError = null;
        }
        catch (Exception ex) when (ex is NoteNotFoundException or NoteAccessDeniedException)
        {
            // Unshared, made read-only or deleted while this note was open — access is re-checked on every save.
            // Nothing was written; stop autosaving and say so loudly, since the latest typing is only in this page.
            _accessLost = true;
            _contentDebouncer.Cancel();
            _metadataDebouncer.Cancel();
            Tabs?.ReportMissing(_note.Id);
            _saveError = "This note is no longer available to you (unshared, made read-only, or deleted). Your latest changes were NOT saved — copy them before leaving.";
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            // Session lost: the unauthorized handler is already sending the browser to /login.
        }
        catch (Exception ex)
        {
            // Surfaced, not swallowed — autosave failures shouldn't disappear silently just
            // because nothing was awaiting this particular save.
            _saveError = $"Autosave failed: {ex.Message}";
        }
        finally
        {
            _saveGate.Release();
            _isSaving = false;
        }

        await InvokeAsync(StateHasChanged);
    }

    /// <summary>
    /// The only place a new note is written. An empty (or whitespace) title is refused so nobody
    /// ends up with an accidental untitled note; on success the draft becomes a real note and the
    /// page shows it in Reading mode. A draft discarded while its create is running still becomes a
    /// note, but that create then leaves the page, and whatever it shows by now, alone.
    /// </summary>
    private async Task SaveNewAsync()
    {
        if (_note is not { } draft || _isSaving || IsBeingReplaced)
        {
            return;
        }

        var title = draft.Title?.Trim() ?? "";
        if (title.Length == 0)
        {
            // The message sits under the title field, which only Source mode has.
            _mode = NoteMode.Source;
            _titleError = "Give the note a title before saving.";
            return;
        }

        _isSaving = true;
        _creatingDraft = draft;
        _saveError = null;
        try
        {
            var created = await NoteService.CreateAsync(title, draft.Tags, draft.Body);
            // The note exists now, whatever has become of the draft.
            RefreshTree();

            // An open "Discard?" question decides what happens next: navigating now would override the answer.
            while (_leaveQuestion is { Task.IsCompleted: false } question)
            {
                await question.Task;
            }

            if (!IsStillWanted(draft))
            {
                return;
            }

            // Set before navigating so the leave-guard doesn't block Save's own navigation. It also keeps this draft,
            // which stays on screen until the saved note has loaded, from being created a second time.
            _draftSaved = true;
            _hasUnsavedChanges = false;
            NavigationManager.NavigateTo($"/notes/{created.Id}");
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            // Session lost: the unauthorized handler is already sending the browser to /login.
        }
        catch (Exception ex)
        {
            if (IsStillWanted(draft))
            {
                _saveError = $"Couldn't save note: {ex.Message}";
            }
        }
        finally
        {
            // A discarded draft's flags were cleared then; by now they may belong to a newer draft or another note.
            if (ReferenceEquals(_creatingDraft, draft))
            {
                _creatingDraft = null;
                _isSaving = false;
            }
        }
    }

    // False once the user has discarded the draft or left the page.
    private bool IsStillWanted(Note draft) => !_disposed && ReferenceEquals(_creatingDraft, draft);

    // A fresh, empty in-memory draft. _draftVersion keys TagInput and TextNoteEditor so the combobox (which keeps its
    // own typed text) and the textarea (its undo history) are rebuilt too.
    private void ResetDraft()
    {
        var now = DateTimeOffset.UtcNow;
        _note = new Note { Id = Guid.Empty, Title = "", Tags = [], CreatedAt = now, UpdatedAt = now, Body = "" };
        _mode = NoteMode.Source;
        _notFound = false;
        _hasUnsavedChanges = false;
        _draftSaved = false;
        _saveError = null;
        _titleError = null;
        _draftVersion++;
    }

    private async Task ConfirmLeaveAsync(LocationChangingContext context)
    {
        // The unauthorized handler's redirect to /login (session ended, or another tab signed in as someone else) is not
        // the user choosing to leave: our own "Discard?" dialog would only stall it, and Keep editing would cancel it.
        // The browser's "Leave site?" prompt (ConfirmExternal) still guards a draft with content.
        if (!HasDraftContent || IsRoute(context.TargetLocation, "login"))
        {
            return;
        }

        var question = _leaveQuestion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            // true = "Discard"; anything else (Keep editing, Esc, backdrop click) stays on the draft.
            var discard = await _confirm.ConfirmAsync("Discard this new note?", "It hasn't been saved.", "Discard", "Keep editing");
            if (!discard)
            {
                context.PreventNavigation();
                return;
            }

            // A create still running for this draft no longer has a say here (see SaveNewAsync).
            if (_creatingDraft is not null)
            {
                _creatingDraft = null;
                _isSaving = false;
            }

            // New Note while already on /notes/new is a same-URL navigation: the router hands this mounted instance
            // identical parameters, so OnParametersSetAsync never runs and the old draft would stay on screen after
            // "Discard". Reset it here. A confirmed navigation anywhere else replaces the draft anyway.
            if (IsNew && IsNewNoteRoute(context.TargetLocation))
            {
                ResetDraft();
            }
        }
        finally
        {
            question.SetResult();
        }
    }

    private bool IsNewNoteRoute(string targetLocation) => IsRoute(targetLocation, "notes/new");

    private bool IsRoute(string targetLocation, string baseRelativePath) =>
        string.Equals(RelativePath(targetLocation), baseRelativePath, StringComparison.OrdinalIgnoreCase);

    // The base-relative path, without query, fragment or trailing slash.
    private string RelativePath(string location)
    {
        // A programmatic NavigateTo("/login?…") reaches the lock as a relative URI, which ToBaseRelativePath rejects
        // (that threw out of this handler and silently failed the navigation), so make it absolute first.
        var relative = NavigationManager.ToBaseRelativePath(NavigationManager.ToAbsoluteUri(location).ToString());
        var end = relative.IndexOfAny(['?', '#']);
        return (end < 0 ? relative : relative[..end]).TrimEnd('/');
    }

    private async Task TrashAsync()
    {
        if (_note is not { } note || _isDeleting)
        {
            return;
        }

        // true = "Move to Trash"; anything else (Cancel, Esc, backdrop click) leaves the note alone.
        var confirmed = await _confirm.ConfirmAsync(
            $"Move \"{DisplayTitle}\" to Trash?", "You can restore it from Trash until you delete it there.", "Move to Trash");
        // Back/Forward still work behind the dialog: never trash a note other than the one asked about.
        if (!confirmed || !ReferenceEquals(note, _note))
        {
            return;
        }

        _isDeleting = true;
        _actionError = null;

        // Cancel any pending autosave and wait for one already in flight to finish, so trashing
        // can never race an autosave write (which could otherwise resurrect the file, or throw
        // against one that's already been moved).
        _contentDebouncer.Cancel();
        _metadataDebouncer.Cancel();
        await _saveGate.WaitAsync();
        try
        {
            await NoteService.TrashAsync(note.Id);

            // Nothing left to flush, and a save already queued behind the gate has nothing to save to.
            _hasUnsavedChanges = false;
            _noteGeneration++;
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            // Session lost: the unauthorized handler is already sending the browser to /login.
            return;
        }
        catch (Exception ex)
        {
            _actionError = $"Couldn't delete the note: {ex.Message}";
            if (_hasUnsavedChanges && !_disposed)
            {
                _metadataDebouncer.Trigger();
            }

            return;
        }
        finally
        {
            _isDeleting = false;
            _saveGate.Release();
        }

        Tabs?.Close(note.Id);
        RefreshTree();
        if (!_disposed)
        {
            NavigationManager.NavigateTo("/");
        }
    }

    private async Task LeaveAsync()
    {
        if (_note is not { } note || _isDeleting)
        {
            return;
        }

        // true = "Leave"; anything else (Cancel, Esc, backdrop click) keeps the share.
        var confirmed = await _confirm.ConfirmAsync(
            $"Leave \"{DisplayTitle}\"?", "You'll lose access to this note. The owner can share it with you again.", "Leave");
        if (!confirmed || !ReferenceEquals(note, _note))
        {
            return;
        }

        _isDeleting = true;
        _actionError = null;
        _contentDebouncer.Cancel();
        _metadataDebouncer.Cancel();
        await _saveGate.WaitAsync();
        try
        {
            // An Edit recipient's typing that is still in a debounce window is saved while there is access to save it with.
            if (_hasUnsavedChanges && !_accessLost)
            {
                await NoteService.AutosaveAsync(note, NoteSaveScope.Metadata);
                _hasUnsavedChanges = false;
            }

            await SharingService.LeaveAsync(note.Id);
            _hasUnsavedChanges = false;
            _noteGeneration++;
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            // Session lost: the unauthorized handler is already sending the browser to /login.
            return;
        }
        catch (Exception ex)
        {
            _actionError = $"Couldn't leave the note: {ex.Message}";
            return;
        }
        finally
        {
            _isDeleting = false;
            _saveGate.Release();
        }

        Tabs?.Close(note.Id);
        RefreshTree();
        if (!_disposed)
        {
            NavigationManager.NavigateTo("/shared");
        }
    }

    private void OpenShare()
    {
        _shareError = null;
        _shareOpen = true;
    }

    private void CloseShare() => _shareOpen = false;

    // The dialog reports Esc/backdrop closes through OpenChanged; opening is driven by OpenShare.
    private void OnShareVisibleChanged(bool visible) => _shareOpen = visible;

    // The page owns the INoteSharingService calls; NoteSharePanel only receives this delegate.
    private Task<IReadOnlyList<ShareRecipientCandidate>> SearchRecipientsAsync(string? term, CancellationToken cancellationToken) =>
        SharingService.SearchRecipientsAsync(_note!.Id, term, 10, cancellationToken);

    // ShareAsync is an upsert, so adding someone and changing their permission are the same call.
    private Task SetShareAsync((Guid UserId, NoteSharePermission Permission) request) =>
        MutateSharesAsync(noteId => SharingService.ShareAsync(noteId, request.UserId, request.Permission));

    private Task RemoveShareAsync(Guid userId) =>
        MutateSharesAsync(noteId => SharingService.UnshareAsync(noteId, userId));

    private async Task MutateSharesAsync(Func<Guid, Task> mutation)
    {
        if (_sharesBusy || _note is not { } note)
        {
            return;
        }

        _sharesBusy = true;
        _shareError = null;
        try
        {
            await mutation(note.Id);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NoteAccessDeniedException or NoteNotFoundException)
        {
            _shareError = ex.Message;
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            // Session lost: the unauthorized handler is already sending the browser to /login.
        }

        try
        {
            var shares = await SharingService.ListSharesAsync(note.Id);
            if (ReferenceEquals(note, _note))
            {
                _shares = shares;
            }
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            // Same: nothing more to show.
        }
        catch (Exception ex) when (ex is NoteAccessDeniedException or NoteNotFoundException)
        {
            _shareError ??= ex.Message;
        }
        finally
        {
            // Rebuilds each row from the model, undoing a permission select the server refused.
            _sharesVersion++;
            _sharesBusy = false;
            RefreshTree();
        }
    }

    // Not awaited: the layout handles its own errors, and nothing here depends on the reload.
    private void RefreshTree() => _ = TreeRefresher?.RequestAsync();

    // Only an owner can change what the tree shows of a note.
    private void RefreshTreeIfMetadataChanged(string title, IReadOnlyList<string> tags)
    {
        if (_access is { IsOwner: false } || (title == _savedTitle && tags.SequenceEqual(_savedTags)))
        {
            return;
        }

        _savedTitle = title;
        _savedTags = tags;
        RefreshTree();
    }

    // Reading follows the body at once. While typing, the outline waits for a pause (_outlineDebouncer), so the whole
    // note isn't parsed on every keystroke.
    private IReadOnlyList<MarkdownHeading> CurrentHeadings()
    {
        if (_mode == NoteMode.Reading || !ReferenceEquals(_headingsNote, _note))
        {
            RefreshHeadings();
        }

        return _headings;
    }

    private void RefreshHeadings()
    {
        if (_note is null || (ReferenceEquals(_headingsNote, _note) && ReferenceEquals(_headingsBody, _note.Body)))
        {
            return;
        }

        _headingsNote = _note;
        _headingsBody = _note.Body;
        _headings = MarkdownRenderer.ExtractHeadings(_note.Body);
    }

    private async Task SelectHeadingAsync(MarkdownHeading heading)
    {
        // Below 900px the outline is in an overlay, which would cover the result.
        Overlays?.Close();

        if (_mode == NoteMode.Source)
        {
            if (_textEditor is not null)
            {
                await _textEditor.RevealLineAsync(heading.Line);
            }

            return;
        }

        _outlineModule ??= await JSRuntime.InvokeAsync<IJSObjectReference>("import", "./js/note-outline.js");
        await _outlineModule.InvokeVoidAsync("scrollToHeading", heading.Id);
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        NavigationManager.LocationChanged -= OnLocationChanged;
        _contentDebouncer.Dispose();
        _metadataDebouncer.Dispose();
        _outlineDebouncer.Dispose();

        // A new note is a draft: leaving without Save must not create it, so there's nothing to flush.
        if (!IsNew && !_accessLost && _hasUnsavedChanges && _note is not null && _note.Id != Guid.Empty)
        {
            // Best-effort final flush so navigating away right after typing doesn't lose the last
            // stretch of edits — always the full scope, so the index isn't left stale either.
            try
            {
                await _saveGate.WaitAsync();
                try
                {
                    await NoteService.AutosaveAsync(_note, NoteSaveScope.Metadata);
                    RefreshTreeIfMetadataChanged(_note.Title, _note.Tags);
                }
                finally
                {
                    _saveGate.Release();
                }
            }
            catch
            {
                // Nothing left to show this to — the component's already tearing down.
            }
        }

        // In-app navigation keeps the runtime alive, so the flush above completes; JS cleanup afterwards.
        if (_lifecycleModule is not null)
        {
            await _lifecycleModule.InvokeVoidAsync("detach", _lifecycleKey);
            await _lifecycleModule.DisposeAsync();
        }

        if (_outlineModule is not null)
        {
            await _outlineModule.DisposeAsync();
        }

        _selfReference?.Dispose();
    }
}
