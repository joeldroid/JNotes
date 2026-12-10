# Plan: One "page tab" for every page that isn't a note

## Goal
Today only notes, plus the one `/notes/new` draft, get tabs. A page that isn't a note (All notes, search, Shared with me, Trash, Tags and the tag pages, My account, Change password, Connected agents, Administration, not-found) gets no tab: it only "remembers" the active note tab. This change adds one **page tab** that all of those pages share. It is always the leftmost tab. Its label and icon follow the page shown in it, and moving between non-note pages reuses it. It can be closed, and it comes back at the start the next time a non-note page is shown. Note tabs keep their current behaviour to its right. The user is deliberately reversing the earlier "a non-note page only remembers the active tab" decision. `/login`, `/setup` and `/Error` are static SSR pages with no layout, so they never have tabs.

### Decisions (to show the user)
1. **There is only one page tab, and it is always first.** It lives outside the note-tab list, so it never moves, is never evicted, and the note tabs' "left to right = oldest to newest" rule is unchanged.
2. **Closing the page tab while it is shown** goes to the *remembered* note tab (the one a plain note click would replace, already marked with `jn-tab-remembered`), or else to the first note tab. That is the note tab you came from.
3. **The page tab has no close button while it is the only tab.** The only places to send the user would be `/` or the current page, and both are non-note pages that would reopen it.
4. **Closing the last note tab while it is shown** uses the existing neighbour rule, with the page tab as the final left neighbour. So it goes to the page tab's URL if the page tab is open, else `/`, which reopens the page tab. The shown draft follows the same rule.
5. **Opening the page tab never closes a note tab.** It is not a "new tab" for `FitNewTab`. It does count as one slot when a new *note* tab measures the strip's capacity. It does not count toward the 20-tab limit, which stays a limit on note tabs, so 21 tabs is the maximum. Reason: going to All notes shouldn't silently close a note, and stored data keeps its 20-tab clamp.
6. **A plain click on a note while the page tab is shown still replaces the remembered note tab**, or appends a tab when there is none. This is today's rule and works like Obsidian. Ctrl/Cmd+click or a middle-click still opens a background note tab.
7. **Workspace persistence remembers whether the page tab is open and its path, never its query or fragment.** Only paths on an allowlist are stored, in canonical form: `/`, `/shared`, `/trash`, `/tags`, `/account`, `/account/change-password`, `/account/agents`, `/settings`. Anything else is stored as `/`. So `/?q=secret` is stored as `/`, and `/tags?path=work` as `/tags`. Reason: search text and tag names are user content, and "nothing a note says is written to the browser's storage" still holds. In memory, within a page load, the tab keeps its full URL, query included.
8. **Backward compatible, no version bump.** There is a new optional trailing JSON property, `pageTabPath`. When it is absent or invalid, the page tab starts closed, until a non-note page is shown. This is the same pattern as `TagsCollapsed`, and `CurrentVersion` stays 1.
9. **Ctrl/middle-click.** A middle-click on the page tab closes it, through workspace.js's existing `.jn-tab` handling, and does nothing when it has no close button. Ctrl/Cmd+click on the page tab, or on any non-note link, stays the browser's (a new browser tab). There is only one page tab, so there is nothing to open "in the background".
10. **In the `/settings` circuit** the same dual-mode code runs, and the page tab there is "Administration". The page tab's link to `/settings` from WebAssembly, and its link to a WASM page from the circuit, are plain hrefs, so the router force-loads them. `MainLayout.CloseTab`'s programmatic `NavigateTo` now force-loads when the target is `/settings`.
11. **Narrow screens (below 900px).** The strip stays hidden and the state is tracked and stored the same way. No capacity is measured, so nothing is ever closed for room there.
12. **Keyboard focus.** Closing a tab that isn't shown still moves the focus to the close button now at the same position, else the left one. When only the page tab is left it has no close button, so the existing fallback focuses the page heading.
13. **Titles come from the URL, through a pure mapping (`PageTabRoute.Title`)**, matching each page's `h1`. A tag page shows its path segments joined by " / " as spelled in the URL, not the tree's merged spelling. Search shows "Search" and not the query. No page needs to report a title.

## Context found
- `src/JNotes.Client/Layout/NoteTabs.cs`: pure tab rules. `NavigatedTo(NoteRoute?)`, `OpenInBackground`, `FitNewTab`, `Close(string key)` → `TabCloseResult(Changed, NavigateTo)`, `Remove`, `SetTitle`, `MarkMissing`, `SetAvailableNotes`, `Views()` → `NoteTabView(Key, Href, Label, Selected, Remembered, Missing, IsDraft)`, `ToStorage()` → `(Tabs, Active)`.
  - Private: `Evict(opened, limit)`, `Limit(int?)` (static), `Neighbour(index)`, `Changes(Action)` (compares `ToStorage()` before and after).
  - `_active` stays set while a non-note page is shown (`Remembered`). The draft's key is `"new"`, and note keys are `Guid.ToString("N")`.
- `src/JNotes.Client/Layout/NoteRoute.cs`: `NoteRoute.Parse(baseRelativePath)` returns null for any non-note URL.
- `src/JNotes.Client/Layout/WorkspaceStorage.cs`: `WorkspaceSnapshot(Version, LeftCollapsed, RightCollapsed, ExpandedFolders, Tabs, ActiveNoteId, bool TagsCollapsed = false)`, `WorkspaceStorage.Parse/Serialize/Empty`, source-generated `WorkspaceJsonContext` (Web defaults, so camelCase).
- `src/JNotes.Client/Layout/NoteTabStrip.razor`: renders `Tabs.Views()`, uses `<nav class="jn-tabs jn-desktop-only" aria-label="Open notes">`, and gives each tab a `jn-tab-link` link plus a `jn-tab-close` button that raises `TabCloseRequest(view.Key, e.Detail == 0)`.
- `src/JNotes.Client/Layout/MainLayout.razor`, the dual-mode layout:
  - Strip condition: `@if (_userId is not null && _tabs.Count > 0)` (line 40).
  - `LoadWorkspaceAsync` calls `_tabs.Restore(snapshot.Tabs, snapshot.ActiveNoteId)` and then `_tabs.NavigatedTo(NoteRoute.Parse(Navigation.ToBaseRelativePath(Navigation.Uri)))` (lines 252–255).
  - `PersistWorkspace` builds the snapshot (lines 278–280).
  - `OnLocationChanged` calls `NavigatedTo` (line 583).
  - `CloseTab` computes `position` from `Views()` and navigates with `forceLoad: RendererInfo.Name != "WebAssembly"` (lines 431–452).
  - The skip-link comment says "up to 20 note tabs".
- `src/JNotes.Web/wwwroot/js/workspace.js`:
  - `tabCapacity()` uses the first `.jn-tab`'s `min-width` (120px) and the strip width.
  - `scrollToActiveTab` targets `.jn-tab-selected, .jn-tab-remembered`, the first in DOM order.
  - `focusCloseButton(index)` falls back to `jnotesUi.focusHeading()`.
  - `noteLink` ignores links inside `.jn-tabs`.
  - `auxclick` on a `.jn-tab` clicks its `.jn-tab-close`.
- `src/JNotes.Web/wwwroot/css/tabs.css`: `.jn-tab` (`min-width: 120px`), `.jn-tab-selected`, `.jn-tab-remembered`, `.jn-tab-missing`.
- Page headings and routes, for the title mapping:
  - `NoteListView.razor` h1 is "All notes", or "Search" when `q` is not blank.
  - `TagNotes.razor`: `/tags` has query `path` / `untagged` ("true", case-insensitive); headings are "Tags", "Notes without a tag", and the segments joined by " / ".
  - `Account` "My account", `ChangePassword` "Change password", `AgentAccess` "Connected agents", `SharedWithMe` "Shared with me", `Trash` "Trash", `Settings` "Administration" (`src/JNotes.Web/Components/Pages/Settings.razor`), `AccessDenied` "/access-denied", `NotFound` "/not-found". Unknown routes render NotFound in place.
- `JNotes.Contracts.Notes.TagTree.PathSegments(string)` is public.
- `src/JNotes.Client/Components/IconName.cs` has `Files`, `Search`, `Users`, `Trash`, `Tags`, `User`, `Settings`, `FileText`.
- Unit tests for the Client's rules are in `tests/JNotes.ApiTests/`: `NoteTabsTests.cs`, `WorkspaceStorageTests.cs`, `NoteRouteTests.cs`. They are pure xUnit; ApiTests references Client.
- Playwright: `tests/JNotes.UiTests/`. Helpers are `Ui.Tabs(page)` (`.jn-tabs`) and `Ui.Tab(page, name)` (`tests/JNotes.UiTests/Infrastructure/Ui.cs` lines 107–112). Tab assumptions appear in `NoteTabsTests.cs`, `WorkspaceTests.cs` and `TagPageTests.cs` (lines 63–65).
- CLAUDE.md rules that apply:
  - Dual-mode components may inject only services registered on both sides. This plan adds no injection.
  - A cross-mode programmatic `NavigateTo` needs `forceLoad`.
  - "No tab ever moves", and the leftmost tab that isn't protected is the oldest.
  - Nothing a note says is stored.
  - Run `dotnet format`.
  - Don't touch the debug containers.
  - Never navigate away from an edited note before "All changes saved".

## Steps

### Phase 1: pure logic and its unit tests (the solution builds and ApiTests pass)

1. **New file `src/JNotes.Client/Layout/PageTabRoute.cs`**: `public static class PageTabRoute` (`using JNotes.Client.Components;`), pure, with no Blazor. Members:
   - `public static string Normalize(string baseRelativeUri)`: drop everything from the first `#`, then return `"/" + rest`. Examples: `""`→`"/"`, `"trash"`→`"/trash"`, `"?q=a"`→`"/?q=a"`, `"tags?path=a%2Fb#x"`→`"/tags?path=a%2Fb"`.
   - A private helper `Path(url)`: the part before `?`, trailing `/` trimmed (but `"/"` stays `"/"`), compared `OrdinalIgnoreCase`.
   - A private helper `Query(url, name)`: split the query on `&`, take the first `k=v` whose key equals `name` (`OrdinalIgnoreCase`), and return `Uri.UnescapeDataString(v.Replace('+', ' '))`. Catch `UriFormatException` and treat it as null.
   - `public static string Title(string pageUrl)`:
     - `/` → "Search" if `q` is not blank, else "All notes".
     - `/shared` → "Shared with me". `/trash` → "Trash".
     - `/tags` → "Notes without a tag" if `untagged` equals "true" (ignoring case); else, if `TagTree.PathSegments(path ?? "")` is not empty, those segments joined with `" / "`; else "Tags".
     - `/account` → "My account". `/account/change-password` → "Change password". `/account/agents` → "Connected agents".
     - `/settings` → "Administration". `/access-denied` → "Access denied".
     - Anything else → "Not found".
   - `public static IconName Icon(string pageUrl)`: `/` gives `Search` with a query, else `Files`. `/shared` → `Users`. `/trash` → `Trash`. `/tags` → `Tags`. `/account*` → `User`. `/settings` → `Settings`. Anything else → `FileText`.
   - `public static string StorablePath(string pageUrl)`: the canonical allowlisted path (lower case, no query), else `"/"`. The allowlist is a private static array: `/`, `/shared`, `/trash`, `/tags`, `/account`, `/account/change-password`, `/account/agents`, `/settings`.
   - `public static string? CanonicalStoredPath(string? stored)`: for untrusted stored values. Return the canonical allowlist entry when `stored` matches one exactly (`OrdinalIgnoreCase`, no query or fragment allowed, at most 64 chars), else null.
   - `public static bool IsServerPage(string pageUrl)`: true when the path is `/settings`. This is the page that lives in the other render mode from WebAssembly.

2. **`src/JNotes.Client/Layout/NoteTabs.cs`**:
   - Extend the view record: `public sealed record NoteTabView(string Key, string Href, string Label, bool Selected, bool Remembered, bool Missing, bool IsDraft, bool IsPage, bool Closable);`. Fix the misplaced `<summary>`/`<param>` doc comments around `TabCloseResult` while there.
   - Add `public const string PageTabKey = "page";` and the fields `private bool _pageTabOpen;` and `private string _pageUrl = "/";`.
   - Update the class doc comment: the page tab is outside `_tabs`, always first, never evicted, and doesn't count toward `MaxTabs`.
   - `Count` stays the number of note tabs, draft included. Document that. Add `public bool PageTabOpen => _pageTabOpen;` and `public bool IsEmpty => !_pageTabOpen && _tabs.Count == 0;`.
   - Add `public string? StoredPagePath => _pageTabOpen ? PageTabRoute.StorablePath(_pageUrl) : null;`.
   - `Restore(IReadOnlyList<WorkspaceTab> tabs, Guid? active, string? pagePath = null)`: also set `_pageTabOpen = pagePath is not null; _pageUrl = pagePath ?? "/";`.
   - `NavigatedTo(NoteRoute? route, string pageUrl = "/")`: inside `Changes`, after `_route = route;`, when `route is null` set `_pageTabOpen = true; _pageUrl = pageUrl;`. Leave the rest unchanged. Do **not** set `_newTab` and do not call `Evict` for the page tab.
   - `Close(string tabKey)`:
     - If `tabKey == PageTabKey`, return `ClosePageTab()`.
     - For note tabs, the shown target becomes `Neighbour(index)?.Href ?? (_pageTabOpen ? _pageUrl : "/")`. This applies to the shown draft too.
   - New private `TabCloseResult ClosePageTab()`:
     - If `!_pageTabOpen || _tabs.Count == 0`, return `new(false, null)`.
     - Otherwise: `var shown = _route is null; _pageTabOpen = false;`. Return `new(true, shown ? (_active ?? _tabs[0]).Href : null)`.
   - `Views()`: build a list. If `_pageTabOpen`, first add `new NoteTabView(PageTabKey, _pageUrl, PageTabRoute.Title(_pageUrl), Selected: _route is null, Remembered: false, Missing: false, IsDraft: false, IsPage: true, Closable: _tabs.Count > 0)`. Then add the note tabs as today, with `IsPage: false, Closable: true`.
   - Make `Limit` an instance method so the page tab takes one slot of a measured capacity but none of `MaxTabs`:
     ```csharp
     private int Limit(int? capacity) =>
         capacity is { } c ? Math.Min(Math.Max(c - (_pageTabOpen ? 1 : 0), 0), MaxTabs) : MaxTabs;
     ```
   - `Changes(Action)`: also capture `StoredPagePath` before and after, and report a change when it differs.
   - `Evict`, `ShowNote`, `ShowDraft`, `RemoveDraft`, `SetAvailableNotes` and `ToStorage` stay unchanged. They only ever touch `_tabs`, so "no tab moves" and "leftmost non-protected tab is the oldest" still hold.

3. **`src/JNotes.Client/Layout/WorkspaceStorage.cs`**:
   - Add a trailing optional parameter `string? PageTabPath = null` to `WorkspaceSnapshot`. Document it: absent or null means the page tab is closed; it is only ever an allowlisted path without a query (`PageTabRoute`).
   - In `Parse`, return `stored with { ..., PageTabPath = PageTabRoute.CanonicalStoredPath(stored.PageTabPath) }`.
   - `CurrentVersion` stays 1, and `Empty` is unchanged.

4. **Unit tests**, which must pass before Phase 2: see "Tests to add or update". The tests are `PageTabRouteTests` (new), and updates and additions in `NoteTabsTests` and `WorkspaceStorageTests`.

### Phase 2: UI wiring

5. **`src/JNotes.Client/Layout/NoteTabStrip.razor`**:
   - Change `aria-label` to `"Open tabs"`. Update the header comment: the page tab comes first.
   - The icon is `view.IsPage ? PageTabRoute.Icon(view.Href) : IconName.FileText`.
   - Render the `<button class="jn-tab-close">` only `@if (view.Closable)`.
   - `TabClass` appends `" jn-tab-page"` when `view.IsPage`.
   - Keep `@key="view.Key"` (the page tab's key is `"page"`).

6. **`src/JNotes.Client/Layout/MainLayout.razor`**:
   - Strip condition: `@if (_userId is not null && !_tabs.IsEmpty)`.
   - `LoadWorkspaceAsync`:
     - `_tabs.Restore(snapshot.Tabs, snapshot.ActiveNoteId, snapshot.PageTabPath);`
     - then:
       ```csharp
       var relative = Navigation.ToBaseRelativePath(Navigation.Uri);
       if (_tabs.NavigatedTo(NoteRoute.Parse(relative), PageTabRoute.Normalize(relative))) { PersistWorkspace(); }
       ```
   - `OnLocationChanged`: the same two-argument call, with `Navigation.ToBaseRelativePath(e.Location)`.
   - `PersistWorkspace`: pass `_tabs.StoredPagePath` as the last constructor argument (`PageTabPath`).
   - `CloseTab`: change the navigation to:
     ```csharp
     // Note pages are WASM pages; the page tab may hold /settings, which is the Server circuit (CLAUDE.md, render modes).
     Navigation.NavigateTo(target, forceLoad: RendererInfo.Name != "WebAssembly" || PageTabRoute.IsServerPage(target));
     ```
     The keyboard-focus logic stays as it is: `position` now counts the page tab, which matches the DOM's `.jn-tab-close` order whenever the page tab has a button. When it has none, it is the only tab left and the JS falls back to the heading.
   - Update comments:
     - Skip link: "the sidebar, the page tab and up to 20 note tabs".
     - Field `_tabs`: "note tabs plus the page tab".
     - `_focusCloseButton`: "-1 or no button left: the heading".
   - No new injections. The component stays dual-mode-safe.

7. **`src/JNotes.Web/wwwroot/css/tabs.css`**:
   - Update the header comment ("the page tab, then the open notes").
   - Update the `.jn-tab-remembered` comment: "The note tab a plain click on a note will replace, while the page tab is shown."
   - Add an empty-bodied hook only if needed. Do **not** give `.jn-tab-page` a different `min-width` or flex basis: `tabCapacity()` reads the first `.jn-tab`'s `min-width`, which is now the page tab's.

8. **`src/JNotes.Web/wwwroot/js/workspace.js`**: comments only.
   - Header: the page tab is a tab, and a middle-click closes it like any tab.
   - `focusCloseButton`: "else (no close button there, e.g. only the page tab is left) the page heading".
   - `scrollToActiveTab`: "the page tab is first in the DOM, so it wins on a non-note page".
   - No behaviour change.

### Phase 3: Playwright suite (see Tests)

9. Update `tests/JNotes.UiTests/Infrastructure/Ui.cs`:
   - Add `public static ILocator PageTab(IPage page) => Tabs(page).Locator(".jn-tab-page");`.
   - Add `public static ILocator TabLabels(IPage page) => Tabs(page).Locator(".jn-tab-label");`.
   - Change the summary of `Tabs` to "The tab strip (the page tab and the note tabs)".
10. Update the existing tests and add `tests/JNotes.UiTests/PageTabTests.cs`, as listed below.

### Phase 4: docs

11. **CLAUDE.md**:
    - "Sidebar → Tabs and workspace":
      - Rewrite the first bullet so it describes one page tab, always first, shared by every non-note page, outside `NoteTabs._tabs`. Its label and icon come from `PageTabRoute` (URL → h1 text). It is never evicted. It takes one slot of a measured capacity but none of the 20. It can't be closed while alone. Closing it while shown goes to the remembered note tab, else the first note tab.
      - Replace "a non-note page only *remembers* the active tab" with "a non-note page shows the page tab (opening it at the start if closed) and keeps the active note tab remembered (`jn-tab-remembered`): a plain note click replaces it".
      - Closing a shown note tab with no note neighbour goes to the page tab's URL, else `/`.
      - Workspace: the optional `PageTabPath` property (an allowlisted path, no query, so search text and tag names are never stored; absent = closed; version still 1).
      - Capacity numbers: "5 at 1280px on a note page, 8 on a list page *including the page tab*".
    - "Render-mode split": add `MainLayout.CloseTab` (target `/settings` from WASM, `PageTabRoute.IsServerPage`) to the programmatic-`NavigateTo` rule.
    - Skip-link sentence: "the sidebar, the page tab and up to 20 note tabs".
    - Tests section: add `PageTabRouteTests` to the list of the Client's pure rule tests. Add `PageTabTests` to the UI "Covers" list.
12. **`docs/README.md`** (Tabs bullet, lines 21–25): add that every page other than a note (lists, search, Trash, tags, My account, Administration) shares one tab at the start of the strip. It follows the page shown and can be closed with its ×, except when it is the only tab. Search text and tag names aren't remembered across reloads, only which page it was on.
13. **`README.md`** line 70: add "plus one tab for the other pages".
14. Run `dotnet format JNotes.slnx` and `dotnet build JNotes.slnx`.

## Tests to add or update

**Unit tests (`tests/JNotes.ApiTests`, run by default):**
- **New `PageTabRouteTests.cs`**:
  - `Normalize` (theory): the five examples from step 1, plus `"#frag"`→`"/"`.
  - `Title` (theory):
    - `/` gives "All notes"; `/?q=x` gives "Search"; `/?q=`, `/?q=+` and `/?q=%20` give "All notes".
    - `/shared`, `/SHARED/` → "Shared with me"; `/trash` → "Trash".
    - `/tags` → "Tags"; `/tags?untagged=true` and `/tags?untagged=TRUE` → "Notes without a tag"; `/tags?untagged=1` → "Tags".
    - `/tags?path=home%2Fgarden` → "home / garden"; `/tags?path=%2F%2F` → "Tags"; `/tags?path=%E0%A4` (bad escape) → "Tags", no throw.
    - `/account`, `/account/change-password`, `/account/agents`, `/settings`, `/access-denied` → their h1 text.
    - `/not-found`, `/whatever` and `/notes/abc` → "Not found".
  - `Icon` (theory): one per row of step 1.
  - `StorablePath`: `/?q=secret`→`/`; `/tags?path=x`→`/tags`; `/Settings/`→`/settings`; `/whatever`→`/`; `/not-found`→`/`; `/account/agents` unchanged.
  - `CanonicalStoredPath`: every allowlist entry round-trips; `/TRASH`→`/trash`; null, `""`, `/login`, `/logout`, `//evil.example`, `https://example.com/`, `/tags?path=x`, `/#x` and a 100-char path → null.
  - `IsServerPage`: true for `/settings` and `/settings?x=1`; false for `/`, `/account` and `/settingsx`.
- **`NoteTabsTests.cs`**:
  - Replace `A_page_that_is_not_a_note_selects_nothing_but_remembers_the_active_tab` with `A_page_that_is_not_a_note_opens_the_page_tab_first_and_remembers_the_active_tab`. Setup: `Three(B)`; `Assert.True(tabs.NavigatedTo(null, "/trash"))`. Expect `Views()[0]` to be `{Key:"page", Href:"/trash", Label:"Trash", Selected:true, IsPage:true, Closable:true}`, B `Remembered`, `ToStorage().Active == B`, `StoredPagePath == "/trash"`, and `Count == 3`.
  - Existing tests that call `NavigatedTo(null)` (`A_plain_click_after_another_page…`, `Restoring_replacing_and_activating…`, `A_reload_on_the_draft…`, `Leaving_the_draft_removes_it…`, `Closing_the_remembered_tab…`, `Removing_a_note_closes_its_tab`) keep compiling through the default `"/"`. Adjust only assertions that inspect `Views()` positionally or count views: use `Views().Where(v => !v.IsPage)` or note keys. In `Closing_the_remembered_tab_remembers_its_neighbour`, `Close(Key(B))` still returns `(true, null)`.
  - Add:
    - `Navigating_between_pages_reuses_the_page_tab`: one `IsPage` view throughout; href and label follow the URL; `/?q=x` gives "Search" with `StoredPagePath` `"/"`.
    - `Going_to_a_note_keeps_the_page_tab_open_but_not_selected`.
    - `A_closed_page_tab_reopens_first`: note tabs A, B, C, D exist and the page tab was closed while not shown. `NavigatedTo(null, "/")` gives keys `["page", A, B, C, D]`.
    - `Closing_the_shown_page_tab_goes_to_the_remembered_note_tab`: `Three(B)`, page shown. `Close("page") == (true, "/notes/{B}")`; no page view; `StoredPagePath` null.
    - `Closing_the_shown_page_tab_with_nothing_remembered_goes_to_the_first_note_tab`: `Restore([A,B], null)`; page shown → `"/notes/{A}"`.
    - `Closing_the_page_tab_while_a_note_is_shown_does_not_navigate`: returns `(true, null)`.
    - `The_page_tab_alone_cannot_be_closed`: `Closable` false; `Close("page") == (false, null)`; still open.
    - `Closing_the_last_shown_note_tab_goes_to_the_page_tab`: target `/trash` (the full URL including a query if one was set, e.g. `"/?q=x"`).
    - `Closing_the_shown_draft_with_only_the_page_tab_left_goes_to_it`: `(false, "/shared")`.
    - Keep `Closing_the_last_tab_goes_to_the_list`, which has no page tab and expects `"/"`.
    - `The_page_tab_takes_a_slot_of_the_capacity_but_is_never_evicted`: page open, 5 background tabs with `capacity: 6` gives 6 views. One more with `capacity: 6` evicts the leftmost note tab (unless it is active), and the page tab is still `Views()[0]`.
    - `The_page_tab_is_not_counted_against_the_twenty_tab_limit`: `Restore(20 ids, ids[0], "/")`, show `ids[0]`, `OpenInBackground(A)`. Then `Count == 20`, `Views().Count == 21`.
    - `Opening_the_page_tab_is_not_a_new_tab_and_closes_nothing`: `Strip(5)`, then `NavigatedTo(null, "/")`. Expect `HasNewTab` false, `FitNewTab(1)` false, `Count == 5`.
    - `A_draft_opened_from_the_page_tab_makes_room_counting_the_page_tab`: page shown, 4 background tabs, `NavigatedTo(Draft)`, `FitNewTab(5)`. Keys are `["page", n1, n2, n3, "new"]`.
    - `Restore_brings_back_the_page_tab`: `Restore([A], A, "/trash")` then show A gives a page view with href `/trash`, not selected. `Restore(..., null)` gives no page view.
    - `Only_a_stored_page_change_is_a_change`: `NavigatedTo(null, "/")` true; again false; `"/?q=x"` false; `"/trash"` true.
- **`WorkspaceStorageTests.cs`**:
  - Add `A_page_tab_path_survives_a_round_trip` with `"/trash"`.
  - Add `Data_stored_before_the_page_tab_existed_reads_with_it_closed`, which reuses the JSON of the `TagsCollapsed` legacy test and expects `PageTabPath` to be null.
  - Add a theory `A_stored_page_tab_path_is_only_an_allowlisted_path` over `"//evil"`, `"/login"`, `"/?q=x"`, `"https://example.com/"` and `"/tags?path=x"`. Each gives `PageTabPath` null while the rest of the snapshot is kept (folders and tabs intact; `Assert.NotSame(WorkspaceStorage.Empty, read)`).

**Playwright (`tests/JNotes.UiTests`, opt-in). Updates:**
- **`NoteTabsTests.A_plain_click_replaces_the_tab_and_a_modified_click_adds_one`**: after the "All notes" click (line 45), expect `ExpectTabsAsync("All notes", titleB, titleA)` and the page tab to have `aria-current=page`. Line 47 and line 54 become `("All notes", titleB, titleA, titleC)`.
- **`Tabs_close_with_the_button_or_a_middle_click`**: replace line 93 with `ExpectTabsAsync(s.Page, "All notes")` and expect `CloseButton(s.Page, "All notes")` to have count 0.
- **`A_draft_has_its_own_tab`**: line 282 becomes `("All notes", titleA, titleC, titleNew)`. Keep the remembered assertion (line 283).
- **`Move_to_Trash_and_Leave_close_the_tab`**: line 316 becomes `("All notes", titleB)`. Line 324 becomes `ExpectTabsAsync(bob.Page, "Shared with me")`.
- **`A_new_note_from_a_list_is_measured_before_the_right_sidebar`**: rework for the page tab's slot, with `SeedManyAsync(8)`.
  1. Ctrl-click `titles[..6]` and expect `["All notes", ..titles[..6]]` with no overflow.
  2. Click New note and expect `["All notes", ..titles[..6], "New note"]`, overflow beside the right sidebar, the draft `aria-current`, and the draft in the viewport.
  3. Discard, ctrl-click `titles[6]`, and expect `["All notes", ..titles[..7]]` with no overflow.
  4. Click New note and expect `["All notes", ..titles[1..7], "New note"]` with the draft in the viewport.
  5. Update the comments: "eight slots at 972px, one is the page tab".
- **`A_narrow_screen_and_Administration_close_nothing_for_room`**: `SeedManyAsync(9)`.
  1. Ctrl-click `titles[..7]` and expect `["All notes", ..titles[..7]]`.
  2. Narrow, New note, widen; expect `["All notes", ..titles[..7], "New note"]`.
  3. `/settings` gives `["Administration", ..titles[..7]]`.
  4. Ctrl-click `titles[7]` and `titles[8]`. Expect `["Administration", ..titles]`, overflow, and `titles[8]` in the viewport.
- **`WorkspaceTests`**:
  - `A_new_note_draft_is_not_stored…`: line 123 becomes `["Trash", titleA, titleB, titleC]`.
  - `Each_user_of_a_browser…`: line 203 becomes `Expect(Ui.TabLabels(s.Page)).ToHaveTextAsync(["All notes"])`.
  - `Sign_out_clears_the_workspace`: line 237 likewise.
  - `Corrupt_or_unavailable_storage_is_harmless`:
    - Line 266 becomes labels `["All notes"]`.
    - The reload now writes a valid workspace over the corrupt one, because the page tab opened. Right after line 266, read `var before = await StoredAsync(...)` and assert that it parses as JSON with `pageTabPath == "/"`.
    - Replace line 285 with `Assert.Equal(before, await StoredAsync(...))`.
  - `Administration_shows_the_same_tabs`:
    - Line 348 becomes `Expect(Ui.Tab(s.Page, "Administration")).ToHaveAttributeAsync("aria-current", "page")`, plus `Expect(Ui.Tab(s.Page, title)).Not.ToHaveAttributeAsync("aria-current", "page")`.
    - Lines 357 and 364 become labels `["Administration"]`.
  - Leave the rest as they are.
- **`TagPageTests`** lines 63–65: keep the remembered assertion. Replace the `.jn-tab-selected` count-0 assertion with `Expect(s.Page.Locator(".jn-tab-selected .jn-tab-label")).ToHaveTextAsync($"Home{t} / garden")`, the URL's spelling. Add a comment that it differs from the merged-spelling heading by design.

**Playwright: new `tests/JNotes.UiTests/PageTabTests.cs`** (`[Collection(UiCollection.Name)]`, 1280×800, `[UiFact]`, seed through `app.SeedNoteAsync`):
1. **`Pages_that_are_not_notes_share_one_tab_at_the_start`**:
   1. Go to `/notes/A` and expect `[A]` with no `.jn-tab-page`.
   2. Click the sidebar's Trash. Expect `["Trash", A]`; the first `.jn-tab` has `jn-tab-page` and `aria-current=page`; A has `jn-tab-remembered`.
   3. Click the sidebar's "Shared with me". Expect `["Shared with me", A]` and `Ui.PageTab` count 1.
   4. Search through the sidebar field (a token, then Enter). Expect `["Search", A]`.
   5. Click the sidebar's "All tags". Expect `["Tags", A]`.
   6. Click tab A. Expect the URL `/notes/A` and the page tab not `aria-current`.
   7. Click the page tab. Expect the URL to end with `/tags` and the page tab `aria-current`.
   8. Use the account menu's My account. Expect `["My account", A]`.
2. **`Closing_the_page_tab`**:
   1. Go to `/notes/A`, ctrl-click B (`[A, B]`), click Trash, and expect `["Trash", A, B]`.
   2. Close "Trash" with its button. Expect the URL `/notes/A` (the remembered tab) and labels `[A, B]`.
   3. Click tab B, then the sidebar's All notes. Expect `["All notes", A, B]` (reopened first).
   4. Click tab B. Focus "Close All notes" and press Enter. Expect the URL to stay `/notes/B`, labels `[A, B]`, and the close button of A focused.
   5. Click Trash, click tab B, close B. Expect the URL `/notes/A`.
   6. Close A. Expect the URL to end with `/trash`, labels `["Trash"]`, and "Close Trash" count 0.
   7. Ctrl-click A in the sidebar (`["Trash", A]`), click tab A, and middle-click the page tab. Expect labels `[A]` and the URL still `/notes/A`.
3. **`Administration_is_the_page_tab_in_the_circuit`**:
   1. Go to `/notes/A`, then `GotoInteractiveAsync("/settings")`. Expect `["Administration", A]` with the page tab `aria-current`.
   2. Click tab A and expect the URL `/notes/A`.
   3. Click the page tab. Expect the URL `/settings` and the h1 "Administration" visible (a force-load).
   4. Close the page tab with its button. Expect the URL `/notes/A` and labels `[A]`.
   5. Go to `/settings`, click tab A, and close A (the shown, last note tab). Expect the URL `/settings`, the h1 "Administration", and labels `["Administration"]`. This checks the forceLoad rule. Without it the WASM router would render Not found.
4. **`The_page_tab_is_remembered_without_its_query`** (could also go in WorkspaceTests; keep it here):
   1. `GotoInteractiveAsync("/?q=zz" + token)` and expect the page tab label "Search".
   2. Wait for localStorage key `jnotes.workspace.v1.{admin id}` to contain `"pageTabPath":"/"`, and assert that it doesn't contain the token.
   3. `GotoInteractiveAsync("/tags?path=" + tagToken)` and wait for `"pageTabPath":"/tags"`. Assert that the stored value doesn't contain `tagToken`.
   4. `GotoInteractiveAsync("/notes/A")`. Expect `["Tags", A]` and the page tab's `href` to be `/tags`.
   5. Close the page tab, wait for `"pageTabPath":null`, and reload `/notes/A`. Expect labels `[A]`.

## Manual verification (for the tester)
- Build and run the unit tests:
  - `dotnet build JNotes.slnx`
  - `dotnet format JNotes.slnx --verify-no-changes`
  - `dotnet test tests/JNotes.ApiTests --filter "FullyQualifiedName~PageTabRouteTests|FullyQualifiedName~NoteTabsTests|FullyQualifiedName~WorkspaceStorageTests"`, then `dotnet test JNotes.slnx`. This needs `jnotes-debug-db` running. Do not stop, recreate or `down` it.
- UI tests: `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests --filter "FullyQualifiedName~PageTabTests|FullyQualifiedName~NoteTabsTests|FullyQualifiedName~WorkspaceTests|FullyQualifiedName~TagPageTests"`, then the whole UI suite: `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests`. Any other failure is probably a selector now matching a page-tab label; scope it to the sidebar or page instead of loosening the app.
- Manual run on a throwaway database and folder, never the user's `jnotes` database:
  ```
  POSTGRES_HOST=localhost POSTGRES_DB=jnotes_pagetab POSTGRES_USER=jnotes POSTGRES_PASSWORD=jnotes \
  NOTES_PATH="$(mktemp -d)/notes" MCP_ENABLED=true \
  ASPNETCORE_URLS=http://localhost:5180 ASPNETCORE_ENVIRONMENT=Development \
  dotnet run --project src/JNotes.Web --no-launch-profile
  ```
  Open http://localhost:5180 and create the admin at `/setup` (you create it yourself). Create two notes, A and B. Use a window at least 1280px wide.
  1. On `/`, the strip shows one tab "All notes" with the Files icon and **no ×**.
  2. Open A, then click Trash in the sidebar. The strip is `Trash | A`: Trash is selected, and A has the faint top line (remembered).
  3. Search, then Shared with me, then a tag folder's "All tags" link, then a tag chip in a note's Reading view. The first tab's label and icon change each time and there is never a second page tab.
  4. Click A's tab, then the page tab. You return to the last non-note page, with the query intact within the session.
  5. From a list page, close the page tab. You land on the remembered note. Click "All notes" in the sidebar and the page tab reappears at the far left, not the right.
  6. Ctrl/Cmd+click the page tab: the browser opens a new browser tab. Middle-click it: it closes (if it has a ×).
  7. Close every note tab while one is shown. The last one lands on the page tab's page.
  8. Account menu, then Administration. The page tab reads "Administration" in the circuit. Click a note tab (force-load), then the page tab (force-load back). Close the shown last note tab while the page tab is Administration: you must land on Administration, not "Not found".
  9. Create a draft with text, while the page tab is Administration and the draft is the only note tab. Close the draft's tab: the "Discard this new note?" dialog, or the browser's leave prompt, must appear before the force-load.
  10. Reload on a note after searching: the page tab reads "All notes" (no query remembered). In DevTools, localStorage `jnotes.workspace.v1.<id>` has `"pageTabPath":"/"` and never the search text or a tag name.
  11. Below 900px no strip shows. Widen the window again and the page tab is there, consistent with the current page.
  12. Keyboard: Tab to a note tab's × that isn't shown and press Enter. Focus moves to the next ×. With only the page tab left, focus goes to the page heading.

## Risks and edge cases
- **The strip now shows on every non-note page for signed-in users at 900px and up**, so the list pages gain one row of height. This is intended, but expect visual or layout tests to notice.
- **Playwright selectors that aren't exact** (`GetByRole(Link, Name = "Edit")` and the like) can now also match a page-tab label such as a tag path. Scope them to the right container.
- **Capacity**: the page tab takes the first slot, so on a list page at 1280px seven note tabs fit, not eight. Reopening the page tab can make the strip overflow, which is accepted: it scrolls, and the next new note tab trims.
- **Cross-mode close**: forgetting the `IsServerPage` forceLoad would render "Not found" when closing the last note tab while the page tab is `/settings`. The UI test covers this.
- **The draft's `NavigationLock`** with a force-loading target (`/settings`) needs a manual check (step 9).
- **The tag-page label uses the URL's spelling**, while the page heading uses the tree's merged spelling. They can differ in case, by design. Don't "fix" this.
- **Two browser tabs share the storage key** (last write wins), as before. The page tab adds one more field to that race.
- **A demoted admin** with a stored `/settings` page tab gets the "not authorized" message on clicking it. That is harmless, and the server authorizes anyway.
- **A malformed note URL** (`/notes/abc`) is not a `NoteRoute`, so it shows in the page tab as "Not found". This is correct.

## Open questions
- **A plain click on a note while the page tab is shown**: replace the remembered note tab (Obsidian-like, today's rule) or always append a new note tab? Default: replace (Decision 6).
- **The search tab's label**: "Search" or "Search: <query>"? Default: "Search". It matches the h1, and the query stays out of the tab.
- **When the page tab is the only tab**, should it be closable at all? Default: no × (Decision 3).

## Out of scope
- Server, `/api`, Core, MCP, EF Core and migrations. None of them are touched.
- `NavMenu`, `TagTreeView`, `AccountMenu` and `NotePage` logic, and the `OpenNoteTabs` handle.
- Renaming `NoteTabs`, `NoteTabStrip` or `OpenNoteTabs`, and changing the storage key or `CurrentVersion`.
- More than one page tab, opening non-note pages in background tabs, drag-reordering tabs, and storing queries or tag names.
- Changing `.jn-tab`'s `min-width` or the 20-note-tab limit.
- Docker, the debug containers and the user's `jnotes` database.

Key files: `src/JNotes.Client/Layout/NoteTabs.cs`, `src/JNotes.Client/Layout/PageTabRoute.cs` (new), `src/JNotes.Client/Layout/WorkspaceStorage.cs`, `src/JNotes.Client/Layout/NoteTabStrip.razor`, `src/JNotes.Client/Layout/MainLayout.razor`, `src/JNotes.Web/wwwroot/css/tabs.css`, `src/JNotes.Web/wwwroot/js/workspace.js`, `tests/JNotes.ApiTests/NoteTabsTests.cs`, `tests/JNotes.ApiTests/WorkspaceStorageTests.cs`, `tests/JNotes.ApiTests/PageTabRouteTests.cs` (new), `tests/JNotes.UiTests/NoteTabsTests.cs`, `tests/JNotes.UiTests/WorkspaceTests.cs`, `tests/JNotes.UiTests/TagPageTests.cs`, `tests/JNotes.UiTests/PageTabTests.cs` (new), `tests/JNotes.UiTests/Infrastructure/Ui.cs`, `CLAUDE.md`, `docs/README.md`, `README.md`.
