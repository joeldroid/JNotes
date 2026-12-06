# Plan: Note tabs, and the workspace (sidebars, open folders, tabs) remembered across reloads

## Goal
Open notes get Obsidian-style tabs above the view header. A plain click on a note replaces the active tab. Ctrl/Cmd+click or a middle-click opens the note in a new tab in the background. The workspace is stored per user in this browser's `localStorage`: whether each sidebar is collapsed, which tree folders are open, and the open tabs with each tab's mode. A reload or a sign-in later restores it without visible flashing. There are no server, API or database changes. Below 900px the strip is hidden and navigation works as it does today.

## Context found
- **Rules (CLAUDE.md):**
  - `MainLayout`, `NavMenu`, `TagTreeView` and `AccountMenu` are dual-mode: they run in WASM and in the `/settings` Server circuit. They may inject only services registered on both sides. JS interop in them needs hand-written `JSDisconnectedException` guards (`BL0016` is off for Client).
  - Prerender is off. `.jn-shell` is the "interactive" marker (`boot.css`, `UiSession.GotoInteractiveAsync`).
  - Page→layout requests go through cascading value objects, not DI. The patterns are `src/JNotes.Client/Layout/NoteTreeRefresher.cs` and `ShellOverlays.cs`.
  - The layout uses no viewport detection; narrow behaviour is CSS (`jn-desktop-only` / `jn-mobile-only` in `shell.css`).
  - Classic scripts loaded by `App.razor` expose `window.jnotes*` objects and use a key-based watcher registry. Patterns: `src/JNotes.Web/wwwroot/js/theme.js` (`watch`/`unwatch`) and `ui.js` (delegated listeners; Escape "clicks the scrim").
  - A new CSS concern goes in its own file, `@import`ed from `src/JNotes.Web/wwwroot/css/app.css`.
  - Client never references Core. Pure Client logic is testable from `tests/JNotes.ApiTests`, which references Client (precedent: `tests/JNotes.ApiTests/LoginUrlTests.cs`, no fixture, no database).
  - UI tests fail on any `console.error`, 4xx/5xx or page error unless a test calls `UiSession.Allow`.
- **`src/JNotes.Client/Layout/MainLayout.razor`:**
  - Owns `_leftCollapsed`, `_rightCollapsed`, `_mobileNavOpen`, `_mobileRightOpen`, `_expanded` (a `HashSet<string>`, OrdinalIgnoreCase; keys are `"recent"`, `"untagged"` and `"tag:" + node.Key`) and `ToggleFolder`.
  - Passes `OnCollapseAll="_expanded.Clear"` to NavMenu.
  - `OnInitializedAsync`: auth check, then `GetMyAccountAsync`, `RefreshRecentAsync`, `RefreshTreeAsync`. The tree is built from the unbounded `ListAsync(new NoteSearchQuery())` (own and shared notes, no bodies).
  - `OnLocationChanged` closes overlays, refreshes Recent, and refreshes the tree after 60 s.
  - `OnAfterRenderAsync(firstRender)` registers `jnotesTheme.watch`. `DisposeAsync` unwatches.
- **`src/JNotes.Client/Pages/NotePage.razor(.cs)`:**
  - One reused instance for `/notes/{id}`, `/notes/{id}/edit` and `/notes/new`.
  - `OnParametersSetAsync` captures `unsavedNote` and calls `SwapNoteAsync`, which cancels the debouncers, takes `_saveGate`, makes a best-effort `Metadata` flush, bumps `_noteGeneration` and swaps.
  - `LoadNoteAsync` sets `_notFound` on `NoteNotFoundException`.
  - `SaveNowAsync` unconditionally sets `_hasUnsavedChanges = false` after a save. This is the follow-ups bug.
  - `TrashAsync` navigates to `/`; `LeaveAsync` to `/shared`.
  - `ConfirmLeaveAsync` (the `NavigationLock`) blocks only a draft with content.
  - The editor is keyed `(_note.Id, _draftVersion)`, so undo history is per load.
- **Note links:**
  - `TagTreeView.razor`: `NavLink href="notes/{id}"` for Recent and the folders, with a `title` attribute.
  - `NoteListItem.razor`: `<a class="jn-note-link" href="/notes/{id}">`.
  - New note: `/notes/new` in `MainLayout.razor` and `NavMenu.razor`.
- **User id** is the `ClaimTypes.NameIdentifier` claim on both sides (`SessionAuthenticationStateProvider.cs:24`, `ClaimsPrincipalFactory.cs:19`).
- **Icons:** `IconName.X` and `IconName.FileText` exist (`src/JNotes.Client/Components/IconName.cs`). The size tokens `--header-h` etc. are in `tokens.css`; app-specific properties go in `variables.css`.
- **UI-test infrastructure:**
  - Each test gets a new browser context built from the fixture's `StorageState`, which is captured right after sign-in on `/`. With "write only on change" it holds no workspace key.
  - Helpers: `UiAppFixture.SeedNoteAsync`, `app.Services`, `Ui.HoldRequestsAsync`, `Ui.Sidebar`, and the `SignInAsync`/`CreateUserAsync` patterns in `ThemeTests.cs`.
- **Follow-ups that tabs make materially worse** (all predate this work):
  1. *Typing during an in-flight autosave is lost if the note is left before the next debounce.* Switching tabs makes leaving a note routine. **The plan fixes it narrowly (Step 2.1).**
  2. *An image upload still running when the note is swapped can lose its link.* More likely with tab switching. Not fixed; documented as a known limitation.
  3. *Leaving the editor briefly renders the outgoing note in Reading.* Cosmetic, more frequent. Not fixed.
  4. *Move to Trash navigates to the list even if another note was opened meanwhile.* The tab is closed by note id, so the right tab closes. The navigation quirk is unchanged.

## Design decisions (settled)
1. **One note per tab, no duplicates.**
   - Opening a note that already has a tab activates that tab.
   - There is at most one draft tab ("New note").
   - **Every new tab goes at the right end** of the strip, wherever the active tab is (Ctrl/Cmd+click and middle-click
     background tabs, the draft, an appended note). A note that takes a tab over (a plain navigation, or Save turning the
     draft into the note) is not a new tab and stays in place; activating a tab doesn't move it. (User decision after
     testing, 2026-12-06; it replaces "after the active tab".)
   - `MaxTabs = 20`. Opening a 21st closes the leftmost tab that is neither active nor the draft (nor the one being opened,
     nor, for a new draft, the tab it was opened from). Since tabs are only appended and never move, that is the tab
     **opened longest ago**, before and after a reload, with nothing about age stored.
   - The strip is one row that scrolls horizontally. The active tab is scrolled into view.
   - **A new tab that doesn't fit closes the leftmost tabs** (user decision after testing, 2026-12-06). "Fits" means the
     tabs at their minimum width (the style sheet's `min-width` on `.jn-tab`, 120px, read from the DOM and not repeated in
     code) fit the strip: 5 at 1280px with both sidebars open (a note page), 8 on a list page, where there is no right
     sidebar. Only the creation of a tab counts: a background
     Ctrl/Cmd/middle-click, the New note draft, a note appended when no tab is active. As many close as it takes, never the
     active or shown tab, the new tab, the draft or the tab behind it; if only those are left the strip overflows and
     scrolls. The 20-tab limit stays as the upper bound. **Nothing else closes tabs:** a narrower strip (window resize,
     the right sidebar appearing, a sidebar toggle), a reload (also on a smaller screen, and for the draft a reload
     recreates), replacing a note, activating a tab, restoring. Existing overflow stays until the next new tab.
   - **Measuring** (`tabCapacity` in `workspace.js`: the strip's width over the minimum, **as the strip is when the tab is
     created**): a background open measures at the click and sends the number with `OpenNoteInNewTab`, so it doesn't
     depend on how many tabs there are and quick successive opens can't see a stale count (`NoteTabs` is the one place
     that counts, on the dispatcher). A tab a navigation added (`NoteTabs.HasNewTab`: New note, or a note appended when no
     tab is active) can't be measured after the render that shows it, because the page's right sidebar has arrived by then
     (tested: it narrows the strip by 260px and makes New note from a list close too many). So `workspace.js` keeps the
     capacity at the last link click (a capturing listener, before Blazor navigates; dropped by Back/Forward), and
     `MainLayout.FitNewTabAsync` asks for it (`navigationCapacity`) and passes it to `FitNewTab`; with no click behind the
     navigation it takes the strip's width then. **No compensation for the right sidebar:** from a list page (8 fit) New
     note closes nothing while the strip has room for the draft, and the right sidebar narrowing it afterwards closes
     nothing either (the draft stays in view: the resize observer scrolls to the active tab); from a note page (5 fit) it
     closes to fit that width. Unknown capacity (no strip, so no tab; the strip hidden below 900px; JS unavailable or
     failing) closes nothing beyond the 20 limit, as does `/settings`' circuit (measurable there, but left out by
     decision) and the first load of a page.
   - After a background open the new tab is scrolled into view (`revealNewTab`) without being activated; the resize
     observer reacts to width only, so a scrollbar appearing doesn't scroll back to the active tab.
2. **The URL is the source of truth.** Every `LocationChanged`, and the first load, runs one sync rule, `NoteTabs.NavigatedTo(route)`:
   - **`/notes/{id}[/edit]`:** if the note has a tab, activate it and set its mode from the URL. Otherwise replace the active tab (a draft tab is replaced too, which is how Save turns the draft into the note in place), or append a tab if nothing is active.
   - **`/notes/new`:** activate the draft tab, or append one at the right end. The previous active tab is remembered as `activeBeforeDraft`.
   - **Any other route:** nothing is shown as selected. The active tab is remembered, so a plain click from a list replaces it, as in Obsidian. The remembered tab gets a subtle visual cue only.
   - **Any route other than `/notes/new`:** the draft tab is removed. A draft exists only while on its URL and is never persisted. When the draft tab goes, the remembered active tab returns to `activeBeforeDraft`, if that tab still exists.
   - The first load applies the same rule.
3. **Ctrl/Cmd+click and middle-click** on an in-app note link (`notes/{guid}` or `notes/{guid}/edit`, inside `.jn-shell`, no `target`, not inside the strip) open a **background** JNotes tab. Nothing navigates, so the `NavigationLock`, drafts and the editor are untouched.
   - The interception is in JS, at width ≥ 900px, and only while a layout has registered a watcher.
   - **A real browser tab is still available:** Shift+click, Ctrl+Shift+click, the right-click context menu, and any modified click below 900px are left to the browser. A modified click on a tab in the strip also goes to the browser (opens a browser tab). New note is never intercepted.
4. **Closing tabs.**
   - Each tab has a close button (`aria-label="Close {label}"`). A middle-click on a tab clicks that button, through JS.
   - Keyboard: Tab to the close button, then Enter or Space. There is no global shortcut: Ctrl/Cmd+W and Ctrl+F4 are browser-reserved, and Ctrl+E is taken.
   - **Closing the shown note tab:** it is removed at once, then the app navigates to the neighbour (right, else left) in that tab's mode, or to `/` if it was the last tab. `SwapNoteAsync` flushes pending edits as on any navigation.
   - **Closing the shown draft tab:** the app only navigates. The draft lock asks "Discard this new note?". If the answer is Keep editing, nothing changes. If Discard, the sync removes the draft tab. Being at the right end, the draft's neighbour is normally the tab on its left (a tab opened while on the draft is to its right and wins), which need not be the tab the draft was opened from. The draft's own **Discard** button is a link to `/`: the list, with the tab the draft was opened from remembered.
   - **Closing a tab that isn't shown:** it is removed with no navigation. If it was the remembered active tab, the neighbour becomes remembered.
5. **Mode per tab.**
   - Each tab stores `Edit`, from the URL. Clicking a tab navigates to `/notes/{id}/edit` or `/notes/{id}`.
   - A sidebar or list link (`/notes/{id}`) opens Reading and updates the tab's mode.
   - A Read recipient's `replace: true` redirect updates the mode through the same sync.
6. **Swapping notes.** Switching tabs is an ordinary navigation, so `SwapNoteAsync` keeps typing safe. **Per-tab scroll position, caret and undo history are not preserved.** The note reloads from the server on every switch, exactly as navigating between notes does today.
7. **Titles and missing notes.**
   - **No titles are written to storage** (privacy on a shared browser profile).
   - The label comes from, in order of preference: the title the page reports (on load, live while the owner edits the title, after a recipient's save adopts the owner's title); the tree's note list (`NoteTabs` keeps its titles, so a tab opened between two loads has one too); the link's title hint passed by the JS on Ctrl/middle-click; else "…". An empty title shows as "Untitled", the draft as "New note".
   - On the **first successful tree load after a restore**, restored tabs whose note isn't in the list are dropped silently, except the tab the URL shows. This covers notes trashed, purged, unshared, left or deleted.
   - Later in the session, a tab whose note disappears from a tree refresh, or that the page reports as not found or access lost, is marked missing: muted and struck through, titled "No longer available". It stays until the user closes it. Opening it shows the page's existing "couldn't be found" alert.
   - Move to Trash and Leave close their own tab before navigating, as they do today.
8. **Storage.**
   - Key: `jnotes.workspace.v1.{userId}`, holding a JSON snapshot `{version, leftCollapsed, rightCollapsed, expandedFolders[], tabs[{noteId, edit}], activeNoteId}`.
   - Written immediately after each change, and only if the serialized string differs from the last write (so the fixture's sign-in writes nothing).
   - Every `localStorage` access is in try/catch in JS: unavailable, `SecurityError` and quota errors mean "not saved"; nothing is logged and nothing goes to the console.
   - Corrupt JSON, a wrong version, or out-of-range data load as defaults or are clamped: at most 20 distinct non-empty tab ids; at most 500 distinct folder keys of at most 1024 characters each; an active id must be one of the tabs.
   - The narrow-screen overlay flags are never stored.
9. **Users and browser tabs.**
   - A different user means a different key, so switching users in one browser shows each their own workspace.
   - **Sign out clears the key** (user decision), so the next sign-in starts with the default layout. Only the Sign out form does this: a lost session (401 redirect) or cleared cookies keep it.
   - Known limitation: another JNotes browser tab still open at sign-out can write the key again if it is used before it notices the lost session.
   - Two JNotes browser tabs share one key: the last write wins, with no live sync (no `storage` event).
10. **No flash.** `MainLayout` renders nothing (the "Loading JNotes…" placeholder stays) until the workspace has loaded:
    - auth state → `jnotesWorkspace.load` (3 s timeout) → apply → `_workspaceReady = true` (set in a `finally`, so a failure still opens the shell with defaults);
    - anonymous visitors are ready at once;
    - the cost is one interop call in WASM and one round trip on `/settings`;
    - on a full load the router's `FocusOnNavigate` has run before the shell exists, so after the first render that has the
      shell the layout focuses the page's `h1` itself (`jnotesUi.focusHeading` in `ui.js`, guarded), once. As before, only a
      heading the page renders at once is focused; a note's, which waits for the note, isn't.
11. **`/settings`** uses the same layout, so it gets the same restored sidebars, folders and strip. No tab is selected there.
    - Tabs are plain `<a href>`, so the Server router force-loads the WASM note page.
    - Closing a tab and Ctrl-clicking a tree note there work through the circuit's JS interop. Every JS call is guarded.
12. **Below 900px** the strip is hidden (`jn-desktop-only`) and the JS doesn't intercept modified clicks. Plain navigation still runs the sync, so the active tab follows the note being read and the tabs are there again when the window is wide.

## Steps

### Phase 1: pure model, storage format, unit tests (builds and runs on its own)
1.1 Create `/Users/joel/Code/Github/JNotes/src/JNotes.Client/Layout/NoteRoute.cs`:
- `public sealed record NoteRoute(Guid? NoteId, bool Edit)`. A draft is `NoteId == null`.
- `public static NoteRoute? Parse(string baseRelativePath)`:
  - strip `?`/`#` and trailing `/`, compare case-insensitively;
  - `notes/new` → draft;
  - `notes/{guid}` → Reading; `notes/{guid}/edit` → Edit;
  - anything else, including `notes/{id}/pdf` and `Guid.Empty`, → null.

1.2 Create `/Users/joel/Code/Github/JNotes/src/JNotes.Client/Layout/WorkspaceStorage.cs`:
- Records:
  - `public sealed record WorkspaceTab(Guid NoteId, bool Edit)`
  - `public sealed record WorkspaceSnapshot(int Version, bool LeftCollapsed, bool RightCollapsed, IReadOnlyList<string> ExpandedFolders, IReadOnlyList<WorkspaceTab> Tabs, Guid? ActiveNoteId)`
- `internal partial class WorkspaceJsonContext : JsonSerializerContext`, marked `[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]` and `[JsonSerializable(typeof(WorkspaceSnapshot))]`. It is source-generated for trim safety and kept Client-local: this is not an `/api` DTO, so it stays out of Contracts' `JNotesJsonContext`.
- `public static class WorkspaceStorage`:
  - `CurrentVersion = 1`
  - `Empty`
  - `Parse(string? json)`: catches `JsonException`/`NotSupportedException`; applies the clamping and validation in decision 8; returns `Empty` on any problem.
  - `Serialize(WorkspaceSnapshot)`

1.3 Create `/Users/joel/Code/Github/JNotes/src/JNotes.Client/Layout/NoteTabs.cs`: a pure class with no Blazor or JS dependencies that implements decisions 1, 2, 4, 5 and 7. Public surface:
- `const int MaxTabs = 20`
- `int Count`
- `void Restore(IReadOnlyList<WorkspaceTab> tabs, Guid? active)`
- `bool NavigatedTo(NoteRoute? route)`: returns true if persisted state changed
- `bool OpenInBackground(Guid noteId, bool edit, string? titleHint)`: if no tab is active, the new tab does not become active
- `TabCloseResult Close(string tabKey)`, where `record TabCloseResult(bool Changed, string? NavigateTo)`
- `bool Remove(Guid noteId)`: used by the page; never navigates
- `bool SetTitle(Guid noteId, string title)`: returns whether the display changed
- `bool MarkMissing(Guid noteId)`
- `bool SetAvailableNotes(IReadOnlyList<NoteSummary> notes)`:
  - updates titles and the missing set;
  - the first call after `Restore` drops missing tabs, except the shown one;
  - returns whether persisted state changed.
- `IReadOnlyList<NoteTabView> Views()`, where `record NoteTabView(string Key, string Href, string Label, bool Selected, bool Remembered, bool Missing, bool IsDraft)`:
  - `Key` is the id in `"N"` format, or `"new"`;
  - `Href` is `/notes/{id}`, `/notes/{id}/edit` or `/notes/new`;
  - `Selected` means the URL shows this tab;
  - `Remembered` means it is the active tab while a non-note page is shown.
- `(IReadOnlyList<WorkspaceTab> Tabs, Guid? Active) ToStorage()`: the draft is excluded; if the draft is active, `activeBeforeDraft` is persisted instead.
- `NavigatedTo` and `OpenInBackground` clear the missing mark for that id.

1.4 Create `/Users/joel/Code/Github/JNotes/src/JNotes.Client/Layout/OpenNoteTabs.cs`, the cascading handle, modelled on `NoteTreeRefresher`:
- `Action<Guid,string>? TitleReported`, `Action<Guid>? MissingReported`, `Action<Guid>? CloseRequested`
- `ReportTitle(id, title)`, `ReportMissing(id)`, `Close(id)`
- XML doc: "a value, not a DI service, so the layout's dual-mode dependencies don't change."

1.5 Add tests in `/Users/joel/Code/Github/JNotes/tests/JNotes.ApiTests/`: `NoteRouteTests.cs`, `WorkspaceStorageTests.cs` and `NoteTabsTests.cs`. They are pure, like `LoginUrlTests`. Cases are listed under "Tests".

### Phase 2: NotePage (builds; behaviour unchanged except the fix)
2.1 **In-flight save fix** in `/Users/joel/Code/Github/JNotes/src/JNotes.Client/Pages/NotePage.razor.cs`:
- Add `private int _editVersion;`, incremented in `OnContentEdited` and `OnMetadataEdited` after the `_accessLost` early return.
- In `SaveNowAsync`, capture `var editVersion = _editVersion;` next to the `title`/`tags` capture, before `AutosaveAsync`.
- Replace `_hasUnsavedChanges = false;` with `if (_editVersion == editVersion) _hasUnsavedChanges = false;`.
- Comment: newer typing keeps the page dirty, so `SwapNoteAsync`/`DisposeAsync` still flush it, and its own debounce is already pending.
- Don't touch `SwapNoteAsync`, `LeaveAsync` or `TrashAsync`.

2.2 Add `[CascadingParameter] private OpenNoteTabs? Tabs { get; set; }` and call it from these places:
- `LoadNoteAsync`, after a successful adopt: `Tabs?.ReportTitle(_note.Id, _note.Title)`.
- The `catch (NoteNotFoundException)` in `LoadNoteAsync`: `Tabs?.ReportMissing(id)`.
- `OnMetadataEdited`, when `!IsNew && _note is not null`: `ReportTitle`. This makes the title live; only the strip re-renders, see 4.3.
- `SaveNowAsync`:
  - in the recipient adoption branch: `ReportTitle(_note.Id, saved.Title)`;
  - in the access-lost catch: `ReportMissing(_note.Id)`.
- `TrashAsync`, after a successful `TrashAsync` and before `NavigateTo("/")`: `Tabs?.Close(note.Id)`. Same in `LeaveAsync`, before `NavigateTo("/shared")`.

### Phase 3: storage script and sidebar/folder persistence (builds; a reload keeps the sidebars and folders)
3.1 Create `/Users/joel/Code/Github/JNotes/src/JNotes.Web/wwwroot/js/workspace.js`, a classic script in the style of `ui.js`/`theme.js`. It defines `window.jnotesWorkspace` with:
- `load(userId)`: validates `/^[0-9a-f-]{36}$/i`; returns a string or `null`, never throws.
- `save(userId, json)`: returns `true`/`false`, never throws.
- `watch(key, dotNetRef)` and `unwatch(key)`: a single current watcher; `unwatch` clears it only if the key matches.
- `revealActiveTab()`: `scrollIntoView({block:'nearest', inline:'nearest'})` on `.jn-tabs .jn-tab-selected, .jn-tabs .jn-tab-remembered`. A `ResizeObserver` on the strip repeats it: the page's right sidebar usually arrives after the call and narrows the strip, which left the active tab out of view after a reload.
- **Clear on sign-out:** remember the last valid `userId` passed to `load`/`save`, and add a delegated `document` `submit` listener: when the form's resolved action is the app's base-relative `logout` (both `AccountMenu` instances post there) and the event isn't `defaultPrevented`, remove `jnotes.workspace.v1.{userId}` inside try/catch. It applies at every width and with or without a watcher, so it is not subject to the listener rules below.

It also has delegated `document` listeners for decision 3:
- `click`: button 0, Ctrl or Meta, no Shift, no Alt.
- `auxclick`: button 1. On a `.jn-tab`, call `preventDefault` and click its `.jn-tab-close`. On a note link, `preventDefault` and open in the background.
- `mousedown`: button 1 on a note link or tab; `preventDefault` stops autoscroll.

Rules for the listeners:
- Do nothing when there is no watcher or `matchMedia('(max-width: 900px)').matches`.
- Resolve the link with `new URL(a.href, document.baseURI)`, same origin only, and match `^notes/([0-9a-f-]{36})(/edit)?/?$` on the base-relative path.
- Call the watcher with `invokeMethodAsync('OpenNoteInNewTab', id, edit, hint).catch(() => {})`, where `hint` is `(a.title || a.textContent).trim()` truncated to 200 characters.
- Never `console.*`.

3.2 `/Users/joel/Code/Github/JNotes/src/JNotes.Web/Components/App.razor`: load `js/workspace.js` inside the existing `@if (RenderModeForPage is not null)` block, next to `ui.js`, before `blazor.web.js`.

3.3 `/Users/joel/Code/Github/JNotes/src/JNotes.Client/Layout/MainLayout.razor`:
- **Fields:** `Guid? _userId`, `bool _workspaceReady`, `string? _lastSavedWorkspace`, `readonly NoteTabs _tabs = new()`, `readonly OpenNoteTabs _tabsHandle = new()`, `readonly string _workspaceWatchKey = Guid.NewGuid().ToString("N")`, `bool _workspaceWatched`, `bool _revealActiveTab`. Update the "Not persisted" comment on the sidebar flags.
- **`OnInitializedAsync`:**
  - Keep the existing auth call.
  - When authenticated, parse `NameIdentifier` into `_userId`, then `await LoadWorkspaceAsync()` before `GetMyAccountAsync`.
  - When not authenticated, set `_workspaceReady = true`.
- **`LoadWorkspaceAsync()`:**
  - `using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3))`
  - `json = await JS.InvokeAsync<string?>("jnotesWorkspace.load", cts.Token, _userId.ToString())`
  - catch `JSException`, `JSDisconnectedException`, `OperationCanceledException` and `InvalidOperationException` → null
  - `snapshot = WorkspaceStorage.Parse(json)`; apply `_leftCollapsed`, `_rightCollapsed`, `_expanded.UnionWith(...)`, `_tabs.Restore(...)`; set `_lastSavedWorkspace` to the serialized form of what was loaded
  - `_tabs.NavigatedTo(NoteRoute.Parse(Navigation.ToBaseRelativePath(Navigation.Uri)))`, then `PersistWorkspace()` if it changed
  - `finally { _workspaceReady = true; }`
- **`PersistWorkspace()`** (synchronous, fire-and-forget):
  - return if `_userId` is null;
  - build the snapshot from the flags, `_expanded` and `_tabs.ToStorage()`;
  - serialize; skip if equal to `_lastSavedWorkspace`;
  - otherwise set `_lastSavedWorkspace` and `_ = SaveWorkspaceAsync(json)`, which calls `JS.InvokeAsync<bool>("jnotesWorkspace.save", …)` and catches `JSDisconnectedException`, `JSException` and `OperationCanceledException`, ignoring them.
- **Markup:**
  - Wrap the whole `div.jn-shell` in `@if (_workspaceReady)`. Keep `#blazor-error-ui` outside it.
  - Extend the existing comment: the shell renders only once the workspace is known, so a collapsed sidebar never flashes open.
- **Toggles:**
  - Replace the inline lambdas for the left and right toggles with `ToggleLeft()`/`ToggleRight()` methods that flip the flag and call `PersistWorkspace()`.
  - `ToggleFolder` calls `PersistWorkspace()`.
  - Add `CollapseAll()` (clear, then persist) and pass it as `OnCollapseAll="CollapseAll"`.
  - Don't change the mobile flags.

### Phase 4: tab strip, sync and new-tab opening (builds; the feature is complete)
4.1 Create `/Users/joel/Code/Github/JNotes/src/JNotes.Client/Layout/NoteTabStrip.razor`. It injects nothing.
- Parameters: `[Parameter, EditorRequired] NoteTabs Tabs`, `[Parameter] EventCallback<string> OnClose`, and `public void Refresh() => StateHasChanged();`.
- Markup:
  - `<nav class="jn-tabs jn-desktop-only" aria-label="Open notes">` containing a `<div role="list" class="jn-tab-list">`;
  - per view, `<div role="listitem" @key="view.Key" class="jn-tab [jn-tab-selected|jn-tab-remembered|jn-tab-missing]">` containing:
    - `<a class="jn-tab-link" href="@view.Href" title="@(view.Missing ? "No longer available" : view.Label)" aria-current="@(view.Selected ? "page" : null)">` with `<SvgIcon Name="IconName.FileText" />` and `<span class="jn-tab-label">`;
    - `<button type="button" class="jn-tab-close" aria-label="Close @view.Label" title="Close" @onclick="() => OnClose.InvokeAsync(view.Key)"><SvgIcon Name="IconName.X" /></button>`.
- Plain links, not `role="tab"`: the tag tree avoided `role="tree"` for the same reason, because those roles promise arrow-key navigation.

4.2 Create `/Users/joel/Code/Github/JNotes/src/JNotes.Web/wwwroot/css/tabs.css` and add `@import url("tabs.css");` after `shell.css` in `app.css`. In `variables.css` add `--tabs-h: 34px;`. Styles:
- `.jn-tabs`: `flex: none`, `height: var(--tabs-h)`, `border-bottom: 1px solid var(--border)`, `background: var(--bg-side)`, `overflow-x: auto`, `scrollbar-width: thin`.
- `.jn-tab-list`: flex row.
- `.jn-tab`: flex `0 1 200px`, `min-width: 120px`, `border-right: 1px solid var(--border)`, `color: var(--muted)`.
- `.jn-tab-selected`: `background: var(--bg)`, `color: var(--text)`.
- `.jn-tab-remembered`: an inset top border in `--faint`.
- `.jn-tab-missing .jn-tab-label`: `text-decoration: line-through`.
- Labels use ellipsis. `:focus-visible` outlines use `var(--link)`, as `.jn-row` does.
- Use native nesting, as `shell.css` does.

4.3 `MainLayout.razor`:
- Render `@if (_userId is not null && _tabs.Count > 0) { <NoteTabStrip @ref="_tabStrip" Tabs="_tabs" OnClose="CloseTab" /> }` as the first child of `div.jn-main`, before `header.jn-view-header`.
- Add a third `CascadingValue Value="_tabsHandle" IsFixed="true"` around `@Body`.
- In `OnInitializedAsync`, wire the handle:
  - `TitleReported` → `if (_tabs.SetTitle(...)) _tabStrip?.Refresh();` (strip only, so typing a title doesn't re-render the tree);
  - `MissingReported` → `MarkMissing`, then `Refresh`;
  - `CloseRequested` → `if (_tabs.Remove(id)) { PersistWorkspace(); StateHasChanged(); }`.
- `OnLocationChanged`: as the first statement inside `InvokeAsync`, `if (_tabs.NavigatedTo(NoteRoute.Parse(Navigation.ToBaseRelativePath(e.Location)))) PersistWorkspace();` and set `_revealActiveTab = true`. Both only once `_workspaceReady` (a navigation during the load must not overwrite what is stored; the load applies the URL itself). The load sets `_revealActiveTab` too.
- `RefreshTreeAsync`: keep the `notes` list. After `_tree = TagTree.Build(notes)`, `if (_tabs.SetAvailableNotes(notes)) PersistWorkspace();`.
- `CloseTab(string key)`: `var r = _tabs.Close(key); if (r.Changed) PersistWorkspace(); if (r.NavigateTo is { } to) Navigation.NavigateTo(to, forceLoad: RendererInfo.Name != "WebAssembly");` — this follows the CLAUDE.md cross-mode rule, although on `/settings` no tab is shown.
- `[JSInvokable] public Task OpenNoteInNewTab(string id, bool edit, string? titleHint) => InvokeAsync(() => { if (_disposed || !Guid.TryParse(id, out var g)) return; if (_tabs.OpenInBackground(g, edit, titleHint)) { PersistWorkspace(); _revealActiveTab = false; StateHasChanged(); } });`
- `OnAfterRenderAsync`:
  - keep the theme watch in `firstRender`;
  - on any render where `_workspaceReady && _userId is not null && !_workspaceWatched`, call `jnotesWorkspace.watch(_workspaceWatchKey, _selfReference ??= DotNetObjectReference.Create(this))` and set the flag;
  - when `_revealActiveTab`, clear it and call `jnotesWorkspace.revealActiveTab()`;
  - guard every call with `JSDisconnectedException`;
  - on the first render that has the shell, unless it is the very first render (then the router's `FocusOnNavigate` finds
    the heading itself), call `jnotesUi.focusHeading` before awaiting anything else (added after testing).
- `DisposeAsync`:
  - null the handle's three delegates;
  - call `jnotesWorkspace.unwatch(_workspaceWatchKey)` (guarded), before `_selfReference.Dispose()`;
  - make sure `_selfReference` is disposed even if the theme watch never ran.

4.4 Check that nothing else needs a change: NavMenu, TagTreeView and NoteListItem keep their plain links, because interception is in JS. Grep `NavigateTo(` in Client to confirm that no new cross-mode target was added besides `CloseTab`.

### Phase 5: UI tests (see below), then `dotnet format JNotes.slnx`.

### Phase 6: documentation
6.1 `/Users/joel/Code/Github/JNotes/docs/README.md`, "Using JNotes": add a **Tabs** bullet:
- a click opens a note in the current tab; Ctrl/Cmd+click or a middle-click opens it in a new tab;
- Shift+click or the context menu opens a browser tab;
- close with × or a middle-click;
- the sidebars, open folders and tabs are remembered in this browser, per user, until you sign out;
- hidden on narrow screens.

6.2 `/Users/joel/Code/Github/JNotes/README.md` features list: one line about tabs and the remembered workspace.

6.3 `/Users/joel/Code/Github/JNotes/docs/plans/obsidian-ui/design.md`: in the decisions table, change "Out of scope: Tabs, …" to drop Tabs and point to the new plan. Change the "Sidebar and folder state across reloads" row to "Done in `3-note-tabs-and-workspace.md`".

6.4 `/Users/joel/Code/Github/JNotes/docs/plans/obsidian-ui/follow-ups.md`:
- mark item 1 done, linking the plan;
- under the code-review list, mark the in-flight autosave bullet fixed;
- note that tabs make the image-upload swap and Reading-flash items more frequent.

6.5 This plan is already saved at `docs/plans/obsidian-ui/3-note-tabs-and-workspace.md`; correct it only where the implementation had to differ.

6.6 **CLAUDE.md: update it (approved by the user)**:
- a "Tabs and workspace" paragraph under "Sidebar": decisions 1–12 in short, `NoteTabs`/`NoteRoute`/`WorkspaceStorage`/`OpenNoteTabs`, the `workspace.js` interception, the `_workspaceReady` gate (note the change to "`.jn-shell` means interactive": it now also means "workspace loaded"), and the storage key;
- an update to the Notes UI autosave paragraph (`_editVersion`);
- a line in the Tests section listing the new classes;
- an update to the "not persisted" wording in the Sidebar section.

## Tests to add or update

**Unit tests** (`tests/JNotes.ApiTests`, pure, no fixture):
- `NoteRouteTests`:
  - new, id and edit routes;
  - uppercase GUID;
  - query, fragment and trailing slash stripped;
  - `notes/{id}/pdf`, `notes/{Guid.Empty}`, `trash`, `""` and `settings` all return null.
- `WorkspaceStorageTests`:
  - a round trip;
  - null, empty, `{not json`, a JSON array, `version: 2` and null lists all give `Empty`;
  - duplicate, empty-Guid and 25 tabs are clamped to 20 distinct;
  - an active id that isn't a tab becomes null;
  - 600 folder keys and an oversized key are clamped.
- `NoteTabsTests`:
  - the first note on an empty set appends;
  - a plain navigation replaces the active tab;
  - navigating to an open note activates it and updates its mode;
  - a non-note route deselects but remembers;
  - a plain click after a non-note page replaces the remembered tab;
  - `OpenInBackground`: appended at the right end, URL state unchanged, no duplicate, doesn't become active when none is;
  - eviction at 21 tabs: the leftmost that isn't active (also with the active tab leftmost); the same tabs go before and
    after a restore, after a history with background opens, a saved draft and a replaced note;
  - fitting (added after testing): a background open with a capacity closes as many leftmost as it takes, skipping the
    active tab, the draft and the tab behind it, and overflows if only those are left; no capacity, or one above 20,
    leaves the 20 limit; opening an open note, restoring, replacing and activating close nothing; a draft or a note
    appended when nothing is active is fitted once, and only while it is still there;
  - a draft is appended at the right end, also after a reload on `/notes/new`; Save (draft → new id) replaces it in place; leaving the draft removes it and restores `activeBeforeDraft`; the draft is excluded from `ToStorage`, which persists `activeBeforeDraft`;
  - `Close` on: the shown note tab (neighbour right, else left, mode kept); the last tab (`"/"`); the shown draft (returns a target, the left neighbour or a tab opened after it, and doesn't remove); a tab that isn't shown (no navigation); the remembered active tab (neighbour remembered);
  - `Remove`;
  - `SetAvailableNotes`: the first call after `Restore` drops missing tabs but keeps the shown one; later calls only mark;
  - titles: page title preferred over the tree title; empty → "Untitled";
  - `MarkMissing`; `NavigatedTo` clears missing.

**UI tests** (`tests/JNotes.UiTests`, opt-in). Add `NoteTabsTests.cs` and `WorkspaceTests.cs` at a 1280×800 viewport. Add helpers `Ui.Tabs(page)` → `page.Locator(".jn-tabs")` and `Ui.Tab(page, name)` → `Ui.Tabs(page).GetByRole(AriaRole.Link, new() { Name = name, Exact = true })`. Add `UiAppFixture.TrashNoteBehindTheAppAsync(UiUser, Guid)`, which calls `INoteFileStore.TrashAsync(owner.Id, id)` and then `INoteIndexReconciler.RescanAsync(owner.Id)`.

`NoteTabsTests`:
- **Fit** (added after testing): at 1280px a full strip of 7 closes the leftmost non-active tab for a Ctrl+click and keeps
  the active leftmost one; three clicks in one task each count the ones before; a resize and a reload close nothing (they
  scroll); the next new tab closes until it fits; replacing and activating close nothing. At 1280px five tabs fit on a
  note page and eight on a list page. New note from a list page with room for the draft closes nothing and the draft is in
  view once the right sidebar has narrowed the strip; with a full list it closes one; from a note page with a full
  strip it closes one to fit the narrower width. At 800px a New note closes nothing, and neither do Ctrl+clicks on
  `/settings`, where the new tab is still scrolled into view.
- **Plain click replaces, modified click adds:** seed A and B (tag folder). Open A. A plain sidebar click on B gives one tab, B, and the URL is B. Then `ClickAsync(new() { Modifiers = [KeyboardModifier.ControlOrMeta] })` on A in the sidebar: two tabs, URL still B, and `context.Pages.Count == 1`. A middle-click (`Button = MouseButton.Middle`) on a third note C in the All-notes list adds a third tab. Clicking tab A navigates to A.
- **Closing:**
  - × on the selected middle tab → the right neighbour is shown;
  - middle-click on a tab that isn't selected closes it without navigating;
  - closing the last tab lands on `/`.
- **Switching tabs keeps typing:**
  - Open A in Edit and B in a background tab. Type a marker in A and click tab B at once, inside the debounce. A's file eventually contains the marker.
  - **In-flight variant (this is the regression test for 2.1):** `HoldRequestsAsync(page, "PUT", /api/notes/{A}$)`. Type "one", wait for "Saving…", type " two", release, wait for the PUT response, then click tab B at once. A's file eventually contains "two".
- **Mode per tab:** A in Edit, B in Reading. Switching back and forth keeps `/notes/A/edit` and `/notes/B`.
- **Draft tab:**
  - New note adds a "New note" tab at the right end;
  - Save turns it into the titled tab in place;
  - a second draft with body text: × on its tab → "Discard this new note?" → Keep editing keeps the tab and the URL; × again → Discard → the tab is gone and the URL is the neighbour;
  - a third draft: its Discard button → Discard → `/`, with the tab the draft was opened from remembered.
- **Trash and leave close the tab:** Move to Trash from a tab: the tab is gone and the URL is `/`. A Read recipient (Bob) who uses Leave: his tab is gone.
- **Rename updates the tab:** edit the title in Source; the tab label changes.
- **Narrow:** at 800×900 `.jn-tabs` is hidden. Widen back to 1280 and the tabs are visible.

`WorkspaceTests`:
- **A draft is never stored** (added after testing): New note, then a background tab opened from the draft; storage holds
  only the notes, with the tab the draft came from as active; a reload on `/notes/new` shows the draft at the right end.
- **Heading focus after a full load** (added after testing): the page's `h1` is focused on `/`, again after a reload, on
  `/trash`, `/account` and `/settings`; a later render of the layout leaves the focus alone; a note's heading isn't focused.
- **Reload restores everything:** collapse the left sidebar, collapse the right sidebar on a note, open the folder `t-{token}`, open 2 tabs (one in Edit), then `GotoInteractiveAsync` the active tab's URL again. Expect:
  - `.jn-sidebar` hidden and the right sidebar hidden;
  - folder `aria-expanded="true"`;
  - the same tab labels, in order;
  - clicking the Edit tab goes to `/edit`.
- **No flash:** use `page.AddInitScriptAsync` with a `MutationObserver` that sets `window.__sawLeft = true` if `.jn-shell:not(.jn-no-left) .jn-sidebar` ever exists. Reload with the left sidebar collapsed and assert it is false.
- **Stale after reload:** open tabs A and B; `TrashNoteBehindTheAppAsync(B)`; reload on A. Only tab A remains, and no 404 is recorded (B is never fetched).
- **Missing during the session:** open A and B; trash B behind the app; trigger a tree refresh (rename A, which requests one). Tab B has `.jn-tab-missing`. Clicking it shows "couldn't be found". This test needs `s.Allow(@"http 404: GET .*/api/notes/")` and `s.Allow(@"console\.error: Failed to load resource: .*404")`.
- **Per user, same browser:**
  1. Throwaway user `tabs{token}` (`ThemeTests` pattern) opens a tab.
  2. `Context.ClearCookiesAsync()`, then sign in as a second throwaway user: no `.jn-tabs`.
  3. Clear cookies again and sign the first user back in: their tab is back.
- **Sign out clears:** a throwaway user collapses the left sidebar and opens a tab, signs out through the account menu, and the `localStorage` key is gone; after signing in again the layout is the default and there is no `.jn-tabs`. Also cover the narrow-screen Sign out button (the second form).
- **Corrupt and unavailable storage:**
  - `EvaluateAsync("k => localStorage.setItem(k, '{not json')", key)`, then reload: the app loads with defaults and no console error.
  - In a second step, `AddInitScriptAsync` overrides `Storage.prototype.setItem` to throw `QuotaExceededError` for `jnotes.*` keys (`blazor.web.js` writes to `localStorage` too, without catching anything); toggling the sidebar still works, with no console error or page error.
- **`/settings`:** admin with tab A open goes to `/settings`. The strip shows A, not selected. Clicking it lands at `/notes/A` with the WASM shell. Closing a tab on `/settings`, then reloading, keeps it closed.

**Existing tests:** none should need behavioural changes. Selectors are scoped to `.jn-sidebar`/roles/exact names, the strip sits outside `.jn-sidebar`, and each test gets a fresh context. The executor must run the whole suite. Watch in particular:
- `NotePageTests.Switching_notes_resets_per_note_state` and `Right_sidebar_toggle_and_mobile_overlays` (the right-toggle state is now stored, but within one test it ends open);
- `ShellTests` (the left toggle on `/settings`);
- `DraftGuardTests` and `TrashTests`;
- non-exact name selectors (`Name = "Edit"`, `"Save"`, `"Discard"`) that could now match a tab or a close button whose title contains those words. Seeded titles avoid them today. If one fails, scope the locator; don't change the app.

## Manual verification (for the tester)
1. Build and check from `/Users/joel/Code/Github/JNotes`:
   - `dotnet build JNotes.slnx`
   - `dotnet format JNotes.slnx --verify-no-changes`
   - `dotnet test JNotes.slnx` (needs `jnotes-debug-db` running; do not recreate it)
   - `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests`
   - `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests --filter "FullyQualifiedName~NoteTabsTests|FullyQualifiedName~WorkspaceTests"`
2. Run a throwaway instance. **Never** use the `jnotes` database or `App_Data`.
   - `POSTGRES_HOST=localhost POSTGRES_DB=jnotes_manual_tabs POSTGRES_USER=jnotes POSTGRES_PASSWORD=jnotes NOTES_PATH=<scratch>/notes DATA_PROTECTION_KEYS_PATH=<scratch>/keys ASPNETCORE_URLS=http://localhost:5199 ASPNETCORE_ENVIRONMENT=Development OLLAMA_URL= dotnet run --project src/JNotes.Web --no-launch-profile`
   - Open http://localhost:5199, create an admin at `/setup`, a member at `/settings`, and about 5 tagged notes.
3. Checks:
   - **Plain and modified clicks:** a plain click in the tree replaces the tab. Cmd/Ctrl+click and middle-click open a background tab; the URL doesn't change and no browser tab opens. Shift+click and right-click → "Open link in new tab" still open a browser tab.
   - **Reload:** collapse both sidebars, open folders, open 4 tabs, one in Edit, then press F5. Everything comes back with no visible sidebar flash. The Edit tab reopens in Source.
   - **Editing across tabs:** type in a note and switch tabs immediately. Come back: the typing was saved ("All changes saved"; also check the `.md` file in `<scratch>/notes`).
   - **Drafts:** New note opens a "New note" tab. Type, then close it: "Discard this new note?". Keep editing keeps it.
   - **Rename:** edit the title; the tab label follows.
   - **Trash:** trash a note from its tab; the tab closes.
   - **Trash in another browser tab:** trash a note in a second browser tab, then reload the first. That note's tab is gone.
   - **Overflow:** open notes with Ctrl+click until the strip is full (5 at 1280px on a note page, 8 on a list). The next one
     appears at the right end and the leftmost tab that isn't active closes, until all fit; the new tab is in view.
     Narrow the window: nothing closes, the strip scrolls; the next new tab closes as many as needed. At 20 tabs
     (a very wide window) the 21st closes the leftmost one that isn't active.
   - **Width:** narrow the window below 900px: the strip is gone and navigation is as before. Widen it again: the tabs are back.
   - **`/settings`:** the same sidebars and tabs. Clicking a tab loads the note; closing a tab there sticks after a reload.
   - **Users:** sign out, sign in as the member: their own empty workspace. Sign out and back in as the admin: the default layout and no tabs (sign out clears it; `localStorage` has no key for the signed-out user).
   - **Storage:** in DevTools, set `jnotes.workspace.v1.<id>` to garbage and reload: the default layout and no console errors. In a private window, storage may be limited, but the app must work.
   - **Light and dark:** tab legibility in both themes.
4. Stop the app and drop the throwaway database (`DROP DATABASE jnotes_manual_tabs WITH (FORCE)` in `jnotes-debug-db`). Don't stop the container.

## Risks and edge cases
- **Gating the shell** adds one interop call before `.jn-shell` appears (one SignalR round trip on `/settings`). Ready is set in a `finally` with a 3 s timeout, so a broken script can't leave the user on "Loading JNotes…" for more than 3 s.
- **Last writer wins** across JNotes browser tabs. A deep link opened in a second browser tab replaces that tab's active tab and may overwrite the stored workspace. This is accepted and documented.
- **Narrow-screen browsing** updates the active tab (decision 12), so the remembered tabs change while narrow.
- **Not preserved on a tab switch:** scroll, caret and undo. Every switch also costs a note GET (and, for an owner, a shares GET), as navigation does today.
- **Image uploads:** an upload still in flight when tabs switch can still lose its link. This is a known limitation from follow-ups, now more frequent.
- **Folder keys contain tag text**; they are removed by Sign out but stay in `localStorage` after a session merely expires. Titles are deliberately not stored.
- **Tree staleness:** a note created in another browser tab and Ctrl-clicked from a fresh list could be marked missing until the next tree refresh. `NavigatedTo` and `OpenInBackground` clear the mark, and only a later refresh re-marks, so this needs a refresh that started before the note existed. Rare.
- **Browser differences:** middle-click cancellation via `auxclick` `preventDefault` works in current Chromium and Firefox. Safari's middle-click is unusual: if it opens a browser tab anyway, that is acceptable.
- **Dual-mode:** every JS call from `MainLayout` must be guarded. `NoteTabStrip` must inject nothing. Never inject `ClientSession` in the layout: it is WASM-only and would break `/settings` with an activation error.
- **Live title reports** re-render only the strip (`_tabStrip.Refresh()`), not the tree. If the executor routes them through the layout's `StateHasChanged`, typing a title re-renders the whole tag tree on every key.

## Resolved questions (user, 2026-12-06)
- Plan approved, with one change: **Sign out clears the stored workspace**.
- The narrow in-flight typing fix (Step 2.1) is **included**.
- **CLAUDE.md may be updated** (Step 6.6).
- All other planner defaults stand: Ctrl/Cmd/middle-click opens in the background; the remembered tab gets a subtle cue on list pages; stale tabs are dropped on restore and marked unavailable during a session; 20-tab limit; New note opens a new tab (at the right end since testing, below).
- After testing: **a new tab that doesn't fit the strip closes the leftmost ones** (decision 1), and **new tabs always open at the right end** of the strip, so at the limit the leftmost tab that isn't
  active is also the one opened longest ago (decision 1); a full page load focuses the page's heading again (decision 10).

## Out of scope
- The notes-by-tag page and breadcrumb links.
- The other follow-ups items, apart from Step 2.1 (image upload during a swap, the Reading flash, Trash's navigation, Restore not refreshing the tree, title-pause tree reloads, stale comments, README screenshots).
- Drag-reordering tabs, split panes, per-tab scroll or undo, live sync between browser tabs, keyboard shortcuts to cycle tabs.
- Any server, `/api`, Core, database or migration change. Contracts' `JNotesJsonContext`. Dockerfile and compose.
- The `jnotes-debug-*` containers (use them, never stop, recreate or `down` them), the user's `jnotes` database and `App_Data`, and the historical `docs/plans/*.md` other than `design.md`/`follow-ups.md` as listed.
