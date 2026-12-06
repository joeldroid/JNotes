# Plan 4: A page that lists notes by tag, with links to it from the note breadcrumb

Follow-up item 2 in [`follow-ups.md`](follow-ups.md). Branch: `notes-by-tag-page`.

## Goal

A new WebAssembly page, `/tags?path=<tag path>`, lists every note filed under a tag folder and all of its sub-folders.
This includes notes shared with the user, which appear under the owner's tags. The folders match the way the sidebar tree
builds them: segments split on `/` and case is ignored. The notes are grouped by relative date, like All notes, and the
page also shows links to its sub-folders. `/tags` alone is an index of the top-level tags (with a separate "N notes without a tag" link, not a chip), and
`/tags?untagged=true` lists the notes that have no tag. On a note, each folder in the breadcrumb and each tag chip in
Reading becomes a link to this page. There are no server, `/api`, Core or database changes.

## Context found

- **Rules (CLAUDE.md):**
  - The notes UI is WASM in `src/JNotes.Client/Pages/`. A routed page is thin: it owns the `INoteService` call and passes
    the data to components that inject nothing (`NoteList.razor`, `SharedWithMe.razor`).
  - Client never references Core. Pure shared logic lives in Contracts (`JNotes.Contracts/Notes/`, tested in
    `tests/JNotes.Tests/Notes/`). Pure Client logic is tested in `tests/JNotes.ApiTests` without a fixture
    (`NoteRouteTests.cs`, `LoginUrlTests.cs`).
  - A new CSS concern goes in its own file, `@import`ed from `src/JNotes.Web/wwwroot/css/app.css`, with native nesting.
  - UI tests fail on any console error or 4xx/5xx unless `UiSession.Allow` is called. Titles and tags must be unique per
    test (`Ui.Unique`, `Ui.Token`). Never assert on whole-list counts.
- **Render mode:** `src/JNotes.Web/Components/PageRenderModes.cs` `ForPath` returns WebAssembly for everything except
  `/login`, `/setup`, `/Error` and `/settings`, so `/tags` is WASM with no change. `src/JNotes.Client/Routes.razor` uses
  `RouteAssemblies`; `src/JNotes.Web/Program.cs:237` already calls
  `.AddAdditionalAssemblies(typeof(JNotes.Client.Routes).Assembly)`, so a new Client page needs no routing change.
  `FocusOnNavigate Selector="h1"`.
- **Tag tree:** `src/JNotes.Contracts/Notes/TagTree.cs`. `PathSegments(tag)` splits on `/`, trims and drops empty segments.
  `Build` groups segments with `OrdinalIgnoreCase`. A folder's `Label` is the spelling most notes use, and `Path` joins
  the labels. `Count` is `SubtreeNotes.Count`, the distinct notes in the subtree. A note is listed only at its exact node.
  `Untagged` collects notes with no usable tag, sorted by title. `TagTreeNode`/`TagTreeResult` records.
- **Sidebar:** `src/JNotes.Client/Layout/TagTreeView.razor`: folder rows are `<button aria-expanded>` toggles, not links.
  Notes are `NavLink`s. `MainLayout.razor`: `RefreshTreeAsync` calls `NoteService.ListAsync(new NoteSearchQuery())`
  (unbounded, no bodies). `OnLocationChanged` already closes the mobile overlays and runs
  `_tabs.NavigatedTo(NoteRoute.Parse(...))`.
- **`NoteSearchQuery.Tag`** (`src/JNotes.Contracts/Notes/NoteSearchQuery.cs`) is "Exact, case-sensitive tag filter". It is
  unused by the UI and is an exact match in `PostgresNoteIndexRepository.SearchAsync`.
- **List components:** `src/JNotes.Client/Notes/NoteGroupList.razor` (`Groups`, `EmptyText`) handles its own
  Loading…/empty states and must be rendered unconditionally. `NoteListItem.razor`: the whole row is one `<a>`, so its tag
  chips can't become links (no nested anchors), and it shows the "Shared by …" chip. `NoteGrouping.GroupByRelativeDate`
  never re-sorts.
- **Note page:** in `src/JNotes.Client/Pages/NotePage.razor`, lines 36–45 fill `ShellSections.Crumb`: `<b>New note</b>`
  for a draft, else `@CrumbFolders<b>@DisplayTitle</b>`. `NotePage.razor.cs:147` defines `CrumbFolders` as
  `string.Concat(TagTree.PathSegments(_note?.Tags.FirstOrDefault() ?? "").Select(segment => segment + " / "))`: the note's
  own spelling, plain text. In Reading, lines 125–135 render `<span class="jn-tag">@tag</span>` inside
  `.jn-props .jn-tags`; that `else` branch also renders for an Edit recipient in Source and for a draft toggled to Reading.
  `IsDraft => _note is { } note && note.Id == Guid.Empty` (line 114). `ConfirmLeaveAsync` (line 662) guards a draft that has
  content. Leaving an existing note flushes through `DisposeAsync`.
- **Tabs:** `src/JNotes.Client/Layout/NoteRoute.cs` `Parse` returns null unless the first segment is `notes`, and strips
  the query first. So `tags?path=…` is "any other route": the active tab is remembered and nothing is selected. No change.
- **CSS:** `.jn-crumb` (`shell.css:244`) is nowrap with an ellipsis and has a nested `& b`. `.jn-tag` (`controls.css:201`)
  uses `color: var(--link)`. `.jn-page-title`, `.jn-page-intro` and `.jn-count` already exist. There is no tag or folder
  icon in `IconName.cs`; don't add one.
- **JS:** `jnotesUi.focusHeading` (`src/JNotes.Web/wwwroot/js/ui.js:57`) focuses the first `h1`.
- **UI-test helpers:** `UiAppFixture.SeedNoteAsync(UiUser owner, string title, string body, params string[] tags)`.
  Sharing: `INoteShareRepository.UpsertAsync(ownerId, noteId, recipientId, permission, DateTimeOffset.UtcNow)`, as in
  `NotePageTests.ShareAsync` (line 382). `Ui.Sidebar`, `Ui.Tabs`, `Ui.Tab`;
  `UiSession.StartAsync(app, user, output, viewport: …)`; `GotoInteractiveAsync`. Existing selectors on `.jn-tag`:
  `LegacyChecklistTests` (`.jn-props .jn-tag` count 0), `CreateNoteTests` and `TrashTests`. **Keep the `jn-tag` class on
  the new links.**

## Design decisions (settled)

1. **URL: `/tags?path=<Uri.EscapeDataString(normalized path)>`.** Also `/tags` for the index and `/tags?untagged=true`
   for Untagged. The page reads them with `[SupplyParameterFromQuery]`, as `NoteList` reads `?q=`. The query encodes any
   character a tag can hold (`?`, `#`, `%`, `&`, `+`, spaces); because the path is one escaped value, a `/` in it never
   meets the path parser. *Rejected:* `/tags/{*Path}` — a tag segment of `.` or `..` would be swallowed by the browser's
   URL normalisation, and `%2E` doesn't prevent that.
2. **Matching is the tree's rule, applied to the subtree.** Both the requested path and each note tag are normalised with
   `PathSegments`. A note matches when any of its tags has the requested segments as a prefix, compared
   `OrdinalIgnoreCase` segment by segment, so `home` matches `home/garden` but not `homework`. The page lists the folder's
   own notes **plus everything under it**, exactly the notes the tree's `Count` counts, so the tree number and the page's
   status bar agree (pinned by a unit test). Shared-with-me notes are included under the owner's tags, as in the tree.
   *Rejected:* exact-path only — its count would disagree with the folder's count, and parent folders that hold only
   sub-folders would show empty pages.
3. **Filter in the browser, no API change.** The page calls `INoteService.ListAsync(new NoteSearchQuery())` (the same
   unbounded, body-less `GET /api/notes` the tree already makes) and filters with new pure Contracts helpers on `TagTree`.
   Order (UpdatedAt descending) is preserved so `NoteGrouping` works unchanged. The exact, case-sensitive
   `NoteSearchQuery.Tag` is deliberately **not** used or changed: matching it to the tree would need
   trim/split/collapse normalisation in SQL, which isn't translatable LINQ. Its doc comment stays true; add a one-line
   remark in CLAUDE.md. *Rejected:* a server-side `TagPath` filter (new SQL, endpoint, `ApiRoutes`, `HttpNoteService` and
   test work for a list the client already gets in one call). *Also rejected:* cascading the layout's `_tree` (pages would
   depend on layout data that can be 60 s stale and arrives after the page).
4. **Heading spelling on the tag page.** The `h1` shows the tree's merged labels (`TagTree.Find(tree, path)?.Path`,
   segments joined with " / ") once loaded. Before the load, and for an unknown tag, it shows the requested normalised
   path. The `h1` is rendered at once so `FocusOnNavigate` finds it.
5. **Breadcrumb spelling on a note (settles the follow-ups bullet).** The note breadcrumb keeps the **note's own
   spelling** of its first tag, as each segment's link text. Each link targets the tag page, which ignores case, so
   "Home / garden" and "home / garden" land on the same page, whose heading shows the merged spelling. Reasons: no tree
   data needed on the note page (no dependency, no flicker when the tree arrives), and it shows what is in the note's
   file. The tree and the tag-page heading use the merged label. *Rejected:* merged labels in the note breadcrumb (needs
   the tree cascaded into `NotePage` and flickers on load).
6. **Which tags link.** The note breadcrumb links each tag segment to that prefix; the title stays `<b>`. Reading's tag
   chips link to each full tag and show the exact spelling, as today. **Not for drafts:** a draft's crumb is "New note" as
   today, and its chips stay plain `<span>`s, because a link would only trigger the "Discard this new note?" prompt. The
   note-list row chips stay plain (the row is already an anchor). The sidebar tree's folder rows stay toggles.
7. **Tag page layout.**
   - **View header crumb:** `Tags` (link to `/tags`), then each ancestor as a link, then `<b>last segment</b>`.
   - **Content:** `h1.jn-page-title` with the path; a `nav aria-label="Folders"` row of `a.jn-tag` links to the child
     folders, each with its count; `NoteGroupList`, always rendered, with `EmptyText` "No notes are tagged “{path}”.".
     For an unknown or empty tag add a `<p>` with an "All tags" link.
   - **Status bar:** "1 note" / "N notes".
   - **No right sidebar:** with no `.jn-right-panels`, the column hides itself.
   - **Index (`/tags`, or a path that normalises to empty):** `h1` "Tags", a link per root folder with its count, then
     "Untagged" with its count when there is any; "No tags yet." otherwise. *(Superseded, see Revision: Untagged is a separate link, not a chip.)*
   - **Untagged:** `h1` "Untagged", crumb `Tags / <b>Untagged</b>`, notes without a usable tag (the same rule as `Build`). *(Superseded, see Revision: heading "Notes without a tag", no `Tags /` crumb.)*
8. **Navigation details.** Query-only changes reuse the instance, so loading happens in `OnParametersSetAsync` with a
   `_loadVersion` guard that discards a stale response. `FocusOnNavigate` doesn't refire on a query-only change, so after
   such a change the page calls `jnotesUi.focusHeading` once in `OnAfterRenderAsync`. Mobile overlays close and tabs are
   remembered through the existing `MainLayout.OnLocationChanged`. Ctrl/Cmd+click on a tag link is left to the browser
   (`workspace.js` intercepts only note links). Every target is a WASM page, so plain `href`s are fine and there is no
   `NavigateTo`.

## Steps

### Phase 1: pure helpers and unit tests (builds; no UI change)

1.1 `src/JNotes.Contracts/Notes/TagTree.cs`: add these public static members. Keep `Build` and the records unchanged,
apart from a private shared helper.
- `string NormalizePath(string tag)` → `string.Join('/', PathSegments(tag))` (`""` when there are no segments).
- `bool IsUnder(string tag, IReadOnlyList<string> pathSegments)` → true when `PathSegments(tag)` has at least
  `pathSegments.Count` items and each of the first ones equals the corresponding `pathSegments[i]` under
  `OrdinalIgnoreCase`. False for an empty `pathSegments`.
- `IReadOnlyList<NoteSummary> NotesUnder(IReadOnlyList<NoteSummary> notes, string path)`: the notes with any tag `IsUnder`
  the path, in input order, each once. Empty list for a path with no segments.
- `IReadOnlyList<NoteSummary> UntaggedNotes(IReadOnlyList<NoteSummary> notes)`: in input order, the notes where no tag has
  segments. Extract `private static bool HasUsableTag(NoteSummary)` and use it in `Build` too, so the two rules can't
  drift.
- `TagTreeNode? Find(TagTreeResult tree, string path)`: walks `Roots`, then `Children`, matching each `PathSegments(path)`
  segment to `Label` with `OrdinalIgnoreCase`. Null for no segments or a missing folder.
- XML docs. On `NotesUnder`: "the folder and everything below it, which is what `TagTreeNode.Count` counts".

1.2 Create `src/JNotes.Client/Notes/TagLinks.cs`:
- `public sealed record TagCrumb(string Label, string Href);`
- `public static class TagLinks` with `public const string IndexHref = "/tags";`,
  `public const string UntaggedHref = "/tags?untagged=true";`,
  `public static string For(string tag)` (`NormalizePath`; empty → `IndexHref`; else
  `"/tags?path=" + Uri.EscapeDataString(normalized)`), and
  `public static IReadOnlyList<TagCrumb> Crumbs(string tag)` (one entry per `PathSegments(tag)` segment; the label is that
  segment as spelled; the href is `For(<segments 0..i joined with '/'>)`).

1.3 Tests (cases under "Tests"): extend `tests/JNotes.Tests/Notes/TagTreeTests.cs`; create
`tests/JNotes.ApiTests/TagLinksTests.cs`; extend `tests/JNotes.ApiTests/NoteRouteTests.cs`.

1.4 Verify: `dotnet build JNotes.slnx`, `dotnet test tests/JNotes.Tests --filter "FullyQualifiedName~TagTreeTests"`,
`dotnet test tests/JNotes.ApiTests --filter "FullyQualifiedName~TagLinksTests|FullyQualifiedName~NoteRouteTests"`.

### Phase 2: the tag page (builds; reachable by URL)

2.1 Create `src/JNotes.Client/Pages/TagNotes.razor`:
- **Directives:** `@page "/tags"`, `@attribute [Authorize]`, `@inject INoteService NoteService`,
  `@inject IAppTimeZoneProvider TimeZoneProvider`, `@inject IJSRuntime JS`.
- **Header comment:** a thin routed page like `SharedWithMe`; it filters the full list in the browser with
  `TagTree.NotesUnder`, the tree's own rule, not `NoteSearchQuery.Tag`, which is exact and case-sensitive.
- **Parameters:** `[SupplyParameterFromQuery(Name = "path")] public string? TagPath { get; set; }` and
  `[SupplyParameterFromQuery(Name = "untagged")] public string? UntaggedValue { get; set; }` (a string, so an unparseable value like `?untagged=1` is ignored instead of throwing; see Revision).
- **State:** `_mode` (Index, Tag or Untagged: Untagged when `Untagged` is set, else Tag when `TagPath.NormalizePath` is
  non-empty, else Index), `_requested` (the normalised path), `_tree`, `_node`, `_groups` (null while loading), `_count`,
  `int _loadVersion`, `bool _parametersSetBefore`, `bool _focusHeading`.
- **`OnParametersSetAsync`:** compute mode and `_requested`; if `_parametersSetBefore` set `_focusHeading = true`, then set
  `_parametersSetBefore = true`; reset `_groups = null` and `_node = null`; `var version = ++_loadVersion;`;
  `notes = await NoteService.ListAsync(new NoteSearchQuery())`; return if `version != _loadVersion`;
  `_tree = TagTree.Build(notes)`; Tag: `_node = TagTree.Find(_tree, _requested)`,
  `filtered = TagTree.NotesUnder(notes, _requested)`; Untagged: `filtered = TagTree.UntaggedNotes(notes)`;
  `_groups = NoteGrouping.GroupByRelativeDate(filtered, DateTimeOffset.UtcNow, TimeZoneProvider.TimeZone)`; catch
  `ApiException ex when ex.IsUnauthorized` and stay loading, as `NoteList` does.
- **`OnAfterRenderAsync`:** if `_focusHeading`, clear it, then `await JS.InvokeVoidAsync("jnotesUi.focusHeading")` in a
  try/catch on `JSException`. Comment: FocusOnNavigate ignores query-only changes.
- **Markup:**
  - `<PageTitle>`: "Tags", "Notes without a tag" or "Tag: {heading}".
  - Crumb `SectionContent` (`ShellSections.Crumb`): `<nav class="jn-crumb-trail" aria-label="Breadcrumb">`. Index:
    `<b>Tags</b>`. Otherwise `<a href="@TagLinks.IndexHref">Tags</a>`, then for Tag each entry of
    `TagLinks.Crumbs(HeadingPath)` except the last as `<span aria-hidden="true"> / </span><a href=…>label</a>`, then
    ` / <b>last</b>`. For Untagged (superseded, see Revision), just `<b>Notes without a tag</b>`. `HeadingPath` is `_node?.Path ?? _requested`.
  - `h1.jn-page-title`, rendered immediately in every mode: Tag: the segments of `HeadingPath` joined with " / ";
    Untagged: "Notes without a tag"; Index: "Tags".
  - **Tag mode:** if `_node is { Children.Count: > 0 }`, `<nav class="jn-tag-folders" aria-label="Folders">` with each
    child as `<a class="jn-tag" href="@TagLinks.For(child.Path)">@child.Label <span class="jn-count">@child.Count</span></a>`;
    then `<NoteGroupList Groups="_groups" EmptyText="@($"No notes are tagged “{HeadingPath}”.")" />`, unconditional; when
    `_groups is { Count: 0 }`, also `<p><a href="/tags">All tags</a></p>`.
  - **Untagged mode:** `NoteGroupList` with "Every note has a tag."
  - **Index mode:** `_tree is null` → `<p class="jn-loading">Loading…</p>`; otherwise
    `<nav class="jn-tag-folders" aria-label="Tags">` with `tree.Roots` as above, plus
    `<a class="jn-tag" href="@TagLinks.UntaggedHref">Untagged <span class="jn-count">n</span></a>` when
    `tree.Untagged.Count > 0`; empty → `<p class="jn-muted">No tags yet.</p>`.
  - Status `SectionContent`: when `_groups` is not null, "1 note" / "N notes", as `SharedWithMe` does. For the index, the
    number of tags.

2.2 Create `src/JNotes.Web/wwwroot/css/tag-page.css`. In `app.css` add `@import url("tag-page.css");` after
`note-list.css`. `.jn-tag-folders { display: flex; flex-wrap: wrap; gap: 6px; margin: 0 0 18px; & .jn-count { color: var(--faint); } }`.

2.3 In `src/JNotes.Web/wwwroot/css/controls.css`, after `.jn-tag`, add a link variant:
```css
a.jn-tag {
    text-decoration: none;
    &:hover { text-decoration: underline; }
    &:focus-visible { outline: 2px solid var(--link); outline-offset: 1px; }
}
```

2.4 In `src/JNotes.Web/wwwroot/css/shell.css`, inside `.jn-crumb`, add `& .jn-crumb-trail { display: inline; }` (keeps the
ellipsis working) and
`& a { color: inherit; text-decoration: none; &:hover { color: var(--text); text-decoration: underline; } &:focus-visible { outline: 2px solid var(--link); outline-offset: 1px; } }`.

### Phase 3: links from the note page

3.1 `src/JNotes.Client/Pages/NotePage.razor.cs`: replace `CrumbFolders` with
`private IReadOnlyList<TagCrumb> Crumbs => TagLinks.Crumbs(_note?.Tags.FirstOrDefault() ?? "");`; update the comment to
"The first tag's folders in the note's own spelling, each a link to its tag page (case-insensitive there)"; add
`using JNotes.Client.Notes;` if missing.

3.2 `src/JNotes.Client/Pages/NotePage.razor`:
- **Breadcrumb `else` branch** (line 43):
  `<nav class="jn-crumb-trail" aria-label="Breadcrumb">@foreach (var c in Crumbs) { <a href="@c.Href">@c.Label</a><span aria-hidden="true"> / </span> }<b>@DisplayTitle</b></nav>`.
  Leave the draft branch unchanged.
- **Tag chips** (lines 130–133): `@if (IsDraft) { <span class="jn-tag">@tag</span> } else { <a class="jn-tag" href="@TagLinks.For(tag)">@tag</a> }`,
  with the comment "a draft's links would only prompt Discard". A tag with no usable segments (for example `"/"`) gets
  `IndexHref`; that's acceptable.

3.3 Grep `NavigateTo(` in `src/JNotes.Client`: there must be no new cross-mode target. Nothing else in the layout,
`NoteRoute` or `workspace.js` changes.

### Phase 4: UI tests (below), then `dotnet format JNotes.slnx`.

### Phase 5: documentation

5.1 **CLAUDE.md:**
- "Sidebar" → "Tag tree" bullet: `/tags?path=` (`Pages/TagNotes.razor`, WASM) lists a folder and its subtree using
  `TagTree.NotesUnder`/`Find`/`UntaggedNotes`. It filters the full `ListAsync` in the browser, so its count equals the
  folder's count. Also cover `/tags` (index) and `/tags?untagged=true`. Folder rows stay toggles.
- "Notes UI" → view-header bullet: the breadcrumb is links (`TagLinks.Crumbs`, the note's own spelling, the first tag's
  folders). Reading's tag chips link to `TagLinks.For(tag)`; a draft's don't. Note that the breadcrumb and tag-page heading
  may differ in case by design, so it isn't "fixed" back.
- "Storage and indexing": after "The list page has no tag filter… `NoteSearchQuery.Tag` still exists in Core", add that
  the tag page doesn't use it (exact and case-sensitive) and matches the tree's rule client-side.
- "The notes screen is split…": mention `TagNotes` as another thin routed page reusing `NoteGroupList`.
- Tests section: `TagLinksTests` in the ApiTests list; `TagPageTests` in the UI "Covers" list.

5.2 `docs/README.md`, the "Folders are tags." bullet: add "Click a tag on a note, or a folder in its breadcrumb, to see
every note under it, sub-folders included (**Tags** lists them all)."

5.3 `README.md:69`: extend the Tag tree line: "…; a tag page lists every note under a folder."

5.4 `docs/plans/obsidian-ui/design.md:18`: change the Breadcrumb row to "Links to the tag page
([`4-notes-by-tag-page.md`](4-notes-by-tag-page.md)); the note's own tag spelling".

5.5 `docs/plans/obsidian-ui/follow-ups.md`: mark item 2 **Done** with a link to `4-notes-by-tag-page.md`; mark the
breadcrumb-spelling bullet resolved: "settled: own spelling in the breadcrumb, merged label on the tag page and in the
tree".

## Tests to add or update

**`tests/JNotes.Tests/Notes/TagTreeTests.cs`** (pure):
- `NormalizePath_joins_trimmed_segments` (theory): `" a // b "` → `"a/b"`, `"///"` → `""`.
- `NotesUnder_matches_the_folder_and_everything_below_it_ignoring_case`: `Home/garden`, `home/garden/beds` and `HOME` all
  match `home`; `garden` doesn't match `home`.
- `NotesUnder_does_not_match_a_segment_prefix`: `homework` and `home-x` don't match `home`.
- `NotesUnder_keeps_input_order_and_lists_a_note_once`: one note with `a/x` and `a/y` appears once, in order.
- `NotesUnder_includes_shared_notes`.
- `NotesUnder_with_an_empty_path_is_empty`: `""` and `"//"`.
- `NotesUnder_count_equals_every_folders_Count`: build a mixed sample, walk every node, check
  `NotesUnder(notes, node.Path).Count == node.Count`.
- `UntaggedNotes_keeps_input_order_and_equals_Build_Untagged`: compare as an id set; include a `"/"`-only tag.
- `Find_returns_the_folder_ignoring_case_and_extra_slashes`: `"HOME//Garden "` finds the `home` → `garden` node, whose
  `Path` is the merged label.
- `Find_returns_null_for_an_unknown_or_empty_path`.

**`tests/JNotes.ApiTests/TagLinksTests.cs`** (pure, like `LoginUrlTests`):
- `For_escapes_the_normalized_path`: `"home/garden"` → `"/tags?path=home%2Fgarden"`.
- `For_escapes_special_characters` (theory): `a?b`, `a#b`, `50% & more`, `c++`, `é`. `Uri.UnescapeDataString` of the value
  round-trips to the normalised tag and the href contains none of the raw `?#&+ ` characters after `path=`.
- `For_an_empty_tag_is_the_index`.
- `Crumbs_link_each_prefix_in_the_given_spelling`: `"Home/ garden /beds"` gives labels `Home`, `garden`, `beds` and hrefs for
  `Home`, `Home/garden`, `Home/garden/beds`.

**`tests/JNotes.ApiTests/NoteRouteTests.cs`:** add `"tags"`, `"tags?path=notes%2Fnew"` and `"tags?untagged=true"` to
`Anything_else_is_not_a_note`.

**UI: new `tests/JNotes.UiTests/TagPageTests.cs`** at 1280×800, admin unless stated. Each test uses `var t = Ui.Token();`.
- `Breadcrumb_opens_the_tag_page_with_sub_folder_notes`: seed A `Home{t}/garden`, B `home{t}/garden/beds`, C `home{t}`,
  D `other{t}`. Open A; the view header has links `Home{t}` and `garden`. Click `garden`: URL matches
  `/tags\?path=Home{t}%2Fgarden$`, `h1` is `home{t} / garden` (the merged label, used by 2 of 3), A and B are listed, C and
  D are not, the "Folders" nav has the `beds` link, the status bar shows "2 notes", and the tab strip has A's tab with
  `.jn-tab-remembered` and no `.jn-tab-selected`.
- `Tag_chip_in_Reading_and_crumb_ancestors_navigate`: from A in Reading, click the `.jn-props a.jn-tag` named
  `Home{t}/garden` and land on the same page. Click the crumb's `home{t}` link: A, B and C are listed (3 notes). Click
  `Tags`: `h1` is "Tags" and the `home{t}` link shows count 3. Click `beds` from the `home{t}/garden` page: only B, and the
  `h1` is focused.
- `Untagged_page_lists_notes_without_tags`: seed an untagged note, go to `/tags`, click the "N notes without a tag" link, see the note.
- `Unknown_tag_shows_the_empty_state`: `/tags?path=nope{t}`; `h1` is `nope{t}`, "No notes are tagged “nope{t}”." is shown,
  the "All tags" link exists. No allow-list needed (no 4xx).
- `Special_characters_round_trip`: seed a note tagged `q{t}/a?b#c 50%&+`. Open it, click the crumb link `a?b#c 50%&+`; the
  note is listed with that `h1` tail.
- `Recipient_sees_a_shared_note_under_the_owners_tag`: admin note `s{t}/x`, shared Read with Bob. Bob opens
  `/tags?path=s{t}`, the note shows the "Shared by" chip, and the crumb on the note leads back there.
- `Leaving_an_edited_note_through_the_breadcrumb_keeps_the_typing`: open A at `/notes/{id}/edit`, type a marker in the body
  and click the crumb link at once; then wait for the file to contain the marker (poll `INoteFileStore`, as `NoteTabsTests`
  does). Don't wait for "All changes saved" first; that is the point (the navigation is in-app, so no `beforeunload`).
- `A_draft_has_no_tag_links`: on `/notes/new`, add a tag, toggle to Reading with Ctrl/Cmd+E. `.jn-props a.jn-tag` has count
  0 and `.jn-props span.jn-tag` has count 1, and the crumb is "New note" with no links. Discard via the Discard button and
  confirm.
- `Narrow_screen_crumb_link_closes_overlays`, at 800×900: on a note, open the right overlay, click a crumb link; the tag page
  shows with `.jn-shell` not having `jn-m-right`.

**Existing tests to re-run:** the whole UI suite, especially `LegacyChecklistTests` (`.jn-props .jn-tag`, still 0),
`CreateNoteTests` (list `.jn-tag` text, unchanged spans), `NotePageTests`, `TagTreeTests`, and `NoteTabsTests` (anything
matching links by a name a crumb link could now share, e.g. an exact tag name; if ambiguous, scope the locator to
`.jn-sidebar`/`.jn-tabs`; don't change the app).

## Manual verification (for the tester)

1. From the repo root: `dotnet build JNotes.slnx`; `dotnet format JNotes.slnx --verify-no-changes`;
   `dotnet test JNotes.slnx` (needs `jnotes-debug-db`; never stop or recreate it);
   `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests --filter "FullyQualifiedName~TagPageTests"`, then the whole UI
   suite.
2. Throwaway instance (never the `jnotes` database or `App_Data`):
   `POSTGRES_HOST=localhost POSTGRES_DB=jnotes_manual_tags POSTGRES_USER=jnotes POSTGRES_PASSWORD=jnotes NOTES_PATH=<scratch>/notes DATA_PROTECTION_KEYS_PATH=<scratch>/keys ASPNETCORE_URLS=http://localhost:5199 ASPNETCORE_ENVIRONMENT=Development OLLAMA_URL= dotnet run --project src/JNotes.Web --no-launch-profile`.
   At http://localhost:5199 create an admin at `/setup`. Create notes tagged `Home/garden`, `home/garden/beds`, `home`,
   `work` and one untagged note. Create a member and share one note with them.
3. Checks: open the `Home/garden` note; the breadcrumb reads "Home / garden / Title" and hovering a segment underlines it.
   Click "garden": heading "home / garden" (merged), both garden notes grouped by date, a "beds" folder link, status bar
   "2 notes" matching the sidebar folder's count. The crumb "Tags" link goes to the index with counts and Untagged. Click a
   tag chip in Reading. Ctrl/Cmd+click a tag link opens a browser tab (not a JNotes tab). Below 900px the crumb links work
   and the overlays close. Light and dark themes: crumb links and tag chips legible, focus ring visible on Tab. As the
   member: the shared note appears on the owner's tag page with its "Shared by" chip. `/tags?path=zzz` shows the empty
   state with no console errors. A new draft toggled to Reading: tags are not links.
4. Stop the app. Drop the database with `DROP DATABASE jnotes_manual_tags WITH (FORCE)` inside `jnotes-debug-db`; don't stop
   the container.

## Risks and edge cases

- **Two full list requests:** each tag page load fetches the full note list (no bodies), as the tree does every 60 s. Fine
  at the expected sizes; a server filter can come later (it would need SQL that normalises segments; `NoteSearchQuery.Tag`
  can't do it as it stands).
- **Heading spelling can change once:** the `h1` shows the requested spelling until the load returns, then the merged one.
  Accepted; the focused element is the same, only its text changes.
- **Breadcrumb versus heading spelling** can differ in case by design (decision 5). Document it in CLAUDE.md.
- **No folder highlight in the tree:** folder rows are buttons, so nothing marks the folder being viewed.
- **Query-only navigation:** `FocusOnNavigate` doesn't fire on it, hence the page's own `focusHeading`. Don't call it on
  the first render, which would double-focus with the router.
- **`+` in a hand-typed URL** may be decoded as a space by the query supplier. Generated links escape it (`%2B`), and a
  test pins that.
- **Stale results:** quick tag-to-tag clicks could show an older response without the `_loadVersion` guard. Keep it.
- **`NoteListItem` chips stay plain:** making them links would nest anchors.
- **The tag index is index-only:** `/tags` is not a search page, and the right column stays hidden there.

## Defaults taken for the open questions

- **Sidebar tree folder rows stay toggles** (no change to `TagTreeView`). The page is reached from a note's breadcrumb,
  Reading tag chips and the page's own links. Alternative, if wanted: make the folder label a link and keep the chevron as
  the toggle (changes the click target and `TagTreeTests`).
- **A tag page includes notes in its sub-folders**, so it matches the folder's count. Exact-path-only is a small change to
  `NotesUnder` if preferred.

## Out of scope

- Any server, `/api`, Core, database or migration change; `NoteSearchQuery.Tag` semantics, `PostgresNoteIndexRepository`,
  `ApiRoutes`, `HttpNoteService`, `JNotesJsonContext`.
- The sidebar tree's behaviour (`TagTreeView`, `MainLayout`, `NavMenu`), the tab rules (`NoteTabs`, `NoteRoute` code,
  `workspace.js`), and `NoteListItem`.
- Tag renaming or merging, tag search syntax, and a server-side tag filter.
- The other follow-ups items; historical plans other than `design.md`/`follow-ups.md`; Dockerfile and compose; the
  `jnotes-debug-*` containers, the user's `jnotes` database and `App_Data`.

## Revision (2026-12-06)

Untagged is not a tag: the index no longer shows it as a chip (the status bar counts only real tags), it is a separate
"N notes without a tag" link below the chips, and its page is headed "Notes without a tag" with no `Tags /` crumb prefix.

## Revision after review (2026-12-06)

- `?untagged=` is read as a string and only `true` counts, because a `bool` query parameter throws on `?untagged=1` and takes
  the whole WASM app down. Pinned by `An_unparseable_untagged_value_is_ignored_not_fatal`.
- Each load clears the previous tree, so going back to `/tags` shows "Loading…" instead of the old index.
- `A_draft_has_no_tag_links` first proves the page is in Reading (title `h1` shown, no `TagInput`), because in Source the
  chips are plain spans anyway. New: `Dot_segments_stay_literal_in_the_tag_url` and a `TagLinks` dot-segment case.
- Known limitation, not fixed: a tag typed in Source and clicked in the breadcrumb within the metadata debounce window can open
  a tag page that doesn't list the note yet (the save is flushed as the note is left); the note is not lost.
- Not changed: only a 401 is handled when loading the page, as on `NoteList`; any other failure reaches `#blazor-error-ui`.
