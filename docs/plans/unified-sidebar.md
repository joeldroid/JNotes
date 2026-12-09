# Plan: Unified sidebar (ribbon merged in, icon + label rows, icon-only rail when collapsed)

Branch: `feature/unified-sidebar`

## Decisions (made with the user)

1. **One sidebar.** The separate ribbon (`nav.jn-ribbon`) is removed and merged into the sidebar. Every entry is a row with an icon and a label.
2. **Icon click.** A plain-link icon navigates. A group icon (Recent, Tags) expands/collapses its group. The whole-sidebar collapse is a separate toggle.
3. **Collapsed = icon-only rail** with title tooltips and aria-labels (not fully hidden). Expanded shows icon + label.
4. **Rail width is 48px** (`--rail-w: 48px`; the ribbon was 44px). The expanded sidebar width stays what ribbon + sidebar were together, so expanded tab capacity is unchanged; check the collapsed-state tab capacity numbers and tests, which move by 4px.
5. **Tags are a collapsible group** (Tags icon, open by default, state remembered as `TagsCollapsed`). It holds the "All tags" link, the tag folders and Untagged. In the rail it is one icon that expands the sidebar and opens the group.
6. **Scope.** Keep the note tab strip and right sidebar unchanged, keep the <900px overlay behaviour, keep remembered workspace state. Account (avatar menu), Switch theme and Administration move into the sidebar footer.

## Goal

The ribbon and the left sidebar become one sidebar: New note, Search, All notes, Shared with me, Recent, Tags, Trash, and a footer with Switch theme, Administration and the account avatar. The sidebar toggle shrinks it to a 48px icon-only rail with tooltips instead of hiding it. In the rail a link icon still navigates, and a group icon (Recent, Tags) expands the sidebar and opens that group.

## Context found

- **Shell markup** `src/JNotes.Client/Layout/MainLayout.razor`: `div.jn-shell` with `jn-no-left`, `jn-no-right`, `jn-m-left`, `jn-m-right`; skip link, `nav.jn-ribbon` (lines ~26–45: Toggle left sidebar with `aria-pressed`, New note, All notes, Shared with me, Trash, Switch theme, admin gear, `<AccountMenu InRibbon="true">`), `aside.jn-sidebar` > `NavMenu`, `.jn-main`, `aside.jn-right`, `footer.jn-status`, `.jn-scrim`. State: `_leftCollapsed`, `_rightCollapsed`, `_mobileNavOpen`, `_expanded` (OrdinalIgnoreCase set); handlers `ToggleLeft`, `ToggleFolder`, `CollapseAll`, `CloseMobileOverlays`, `PersistWorkspace`, `LoadWorkspaceAsync`; theme via `ThemeIcon`, `ThemeTitle`, `ToggleThemeAsync` (already guarded for `JSDisconnectedException`).
- **Sidebar content** `NavMenu.razor`: vault header (logo, "JNotes", `.jn-nav-new` icon link, "Collapse all"), search `label.jn-search`, `nav.jn-tree` > `TagTreeView`, `.jn-version`, `<AccountMenu InRibbon="false">` (narrow disclosure variant). Injects only `NavigationManager`.
- **Tree** `TagTreeView.razor`: All notes (count), All tags (`href="tags"`), Shared with me (count), Recent (`h2` > `button`, key `"recent"`), a folder per root (`"tag:"+Key`), Untagged (`"untagged"`), Trash. Rows are `.jn-row` with no icons except chevrons and FileText on Recent's notes.
- **Account** `AccountMenu.razor`: two variants, `InRibbon` (a `PopoverMenu`, `Placement="right-end"`, trigger `jn-avatar jn-account-toggle`) and a `.jn-mobile-only` disclosure. Sign out is a `<form method="post" action="/logout">` in both.
- **PopoverMenu** has no state and no interop, works in both modes. `ui.js` `place()` flips a `right-end` menu left if it does not fit.
- **Icons** `Components/IconName.cs` + `IconPaths.cs` (Lucide 1.87.0). Present: PanelLeft, SquarePen, Search, Files, Users, Trash, Settings, Moon/Sun, ChevronRight, ChevronsDownUp, FileText. Missing: History (Recent) and Tags. From lucide-static 1.87.0:
  - `history`: `<path d="M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8"/><path d="M3 3v5h5"/><path d="M12 7v5l4 2"/>`
  - `tags`: `<path d="M13.172 2a2 2 0 0 1 1.414.586l6.71 6.71a2.4 2.4 0 0 1 0 3.408l-4.592 4.592a2.4 2.4 0 0 1-3.408 0l-6.71-6.71A2 2 0 0 1 6 9.172V3a1 1 0 0 1 1-1z"/><path d="M2 7v6.172a2 2 0 0 0 .586 1.414l6.71 6.71a2.4 2.4 0 0 0 3.191.193"/><circle cx="10.5" cy="6.5" r=".5" fill="currentColor"/>`
- **Workspace** `Layout/WorkspaceStorage.cs`: `WorkspaceSnapshot(int Version, bool LeftCollapsed, bool RightCollapsed, IReadOnlyList<string> ExpandedFolders, IReadOnlyList<WorkspaceTab> Tabs, Guid? ActiveNoteId)`, `CurrentVersion = 1`, own source-generated `WorkspaceJsonContext`. `LeftCollapsed` today means "hidden"; after this change it means "rail", so stored data stays valid with no version bump.
- **CSS** `wwwroot/css/shell.css`: `grid-template-columns: var(--ribbon-w) var(--jn-left-column) minmax(0,1fr) var(--jn-right-column)`; `.jn-no-left` hides the sidebar; `.jn-ribbon` is column 1; `.jn-status` spans `3 / -1`; `.jn-right` is column 4; below 900px the ribbon is hidden and the sidebar is a fixed overlay `min(300px, 86vw)`. `tokens.css`: `--ribbon-w: 44px; --left-w: 264px`. `controls.css` has `.jn-visually-hidden`, `.jn-icon-btn`, `.jn-avatar`, and 40px touch targets below 900px.
- **Tab capacity** `workspace.js` `tabCapacity()` measures the strip; CLAUDE.md pins "5 at 1280px on a note page, 8 on a list page". Today the left side takes 44 + 264 = 308px. Keep the **expanded sidebar at 308px** so those numbers stay. The rail at 48px leaves the strip 4px narrower than the old ribbon-only state; check `NoteTabsTests` and `WorkspaceTests` for any capacity assertion made while collapsed.
- **JS** `wwwroot/js/ui.js`: Escape clicks `.jn-shell:is(.jn-m-left,.jn-m-right) > .jn-scrim`, skip link. No change needed. The `/logout` listener in `workspace.js` is delegated.
- **Project rules that apply:** dual-mode components (`MainLayout`, `NavMenu`, `TagTreeView`, `AccountMenu`) inject only dual-registered services; any JS interop needs a hand-written `JSDisconnectedException` guard (BL0016 is off in Client); sign out stays a plain form POST; `.jn-shell` only in `MainLayout`; rows are buttons/links with `aria-expanded`, not `role="tree"`; folder rows stay toggles, not links; no viewport detection in C#.
- **Tests that reference the ribbon or sidebar** (`tests/JNotes.UiTests/`): `AccountTests.cs` (41, 84, 98, 105: `.jn-ribbon .jn-account-toggle`), `RenderModeBoundaryTests.cs:36`, `ShellTests.cs` (42, 150–151), `ThemeTests.cs` (39, 116), `WorkspaceTests.cs` (34–84, 221–243, 262, 278–281, 322–325, 386, 418–420), `NotePageTests.cs:302–334` (`Every_ribbon_action_is_reachable_on_a_narrow_screen`), `Infrastructure/Ui.cs:67–79` (`Sidebar`, `NewNoteButton`; `UiAppFixture.cs:158` waits on `Ui.NewNoteButton`, which must stay one visible link named exactly "New note"). ApiTests: `tests/JNotes.ApiTests/WorkspaceStorageTests.cs`.
- **Docs that mention the ribbon:** `docs/README.md:27`, `docs/authentication.md:5,12`; comments in `Pages/Account.razor:160` and `wwwroot/js/theme.js:28`.

## Steps

### Phase A: Building blocks (no visible change; builds; ApiTests green)

1. **`IconName.cs` / `IconPaths.cs`.** Add `History` and `Tags` with the markup quoted above, as raw-string constants like the existing ones.
2. **`WorkspaceStorage.cs`.** Add a trailing optional positional parameter `bool TagsCollapsed = false` to `WorkspaceSnapshot` (existing 6-argument call sites keep compiling; JSON without `tagsCollapsed` reads as `false`). Keep `CurrentVersion = 1`. Update the `LeftCollapsed` doc comment: "true = the sidebar is the icon rail". `Empty` is unchanged.
3. **`tokens.css`.** Rename `--ribbon-w: 44px` to `--rail-w: 48px`. Set `--left-w: 308px` (the old ribbon + sidebar width). Grep `--ribbon-w` and `--left-w` across `wwwroot/css` and update every use.

### Phase B: Components (the solution builds at the end)

4. **`MainLayout.razor` markup.**
   - Delete the `<nav class="jn-ribbon">` block.
   - Shell class: replace `_leftCollapsed ? "jn-no-left"` with `Rail ? "jn-rail"`, where `private bool Rail => _leftCollapsed && !_mobileNavOpen;` (the rail exists only while the narrow overlay isn't open, so C# and CSS agree without viewport detection).
   - Give the `aside.jn-sidebar` `id="jn-sidebar"`.
   - Update the skip-link and header comments (no ribbon).
   - Pass to `NavMenu`: `Rail`, `TagsOpen="!_tagsCollapsed"`, `OnToggleSidebar="ToggleLeft"`, `OnExpandSidebar="ExpandSidebar"`, `OnToggleTags="ToggleTags"`, plus the existing parameters (`ThemeIcon`, `ThemeTitle`, `OnToggleTheme`, `DisplayName`, `Initials`, the tree, Recent, `Expanded`, `OnToggle`, `OnCollapseAll`).
5. **`MainLayout.razor` code.**
   - Field `_tagsCollapsed`; `LoadWorkspaceAsync` reads `snapshot.TagsCollapsed`; `PersistWorkspace` passes it.
   - `ToggleFolder(key)`: if `Rail`, set `_leftCollapsed = false; _expanded.Add(key)` (open, never close, because the rail never showed it as open); else toggle as now; then persist.
   - New `ToggleTags()`: if `Rail`, `_leftCollapsed = false; _tagsCollapsed = false;` else flip `_tagsCollapsed`; then persist.
   - New `ExpandSidebar()`: if `_leftCollapsed`, clear it and persist (used by the rail's search icon).
   - `ToggleLeft` and `CollapseAll` unchanged ("Collapse all" clears folders and Recent but leaves the Tags group open). Nothing new is injected.
6. **`NavMenu.razor`** (dual-mode; may use JS only through `ElementReference.FocusAsync`, guarded).
   - New parameters: `bool Rail`, `bool TagsOpen`, `EventCallback OnToggleSidebar`, `OnExpandSidebar`, `OnToggleTags`.
   - Structure, in order:
     1. `div.jn-vault`: the toggle first (`<button type="button" class="jn-icon-btn jn-desktop-only jn-sidebar-toggle" aria-label="Toggle left sidebar" aria-expanded="@(!Rail)" aria-controls="jn-sidebar" title="@(Rail ? "Expand sidebar" : "Collapse sidebar")" @onclick="OnToggleSidebar">` with `PanelLeft`; keep the accessible name "Toggle left sidebar"), then logo and "JNotes" in `span.jn-vault-name`, a spacer, and "Collapse all" inside `<AuthorizeView>` only when `!Rail`. Remove the old header `.jn-nav-new` icon link.
     2. Inside `<AuthorizeView Context="auth">`: the **New note** row (`<a class="jn-row jn-nav-new" href="/notes/new" title="@RailTitle("New note")">` with `SquarePen` and `span.jn-row-name`); the **Search** control: in the rail a `button.jn-row` titled and labelled "Search notes" that calls `ExpandForSearchAsync`, otherwise the existing `label.jn-search` with `@ref="_searchInput"` on its input.
     3. `nav.jn-tree` > `TagTreeView` with `Rail`, `TagsOpen`, `OnToggleTags`.
     4. `.jn-version` unchanged (CSS hides it in the rail).
     5. New `div.jn-sidebar-foot` inside `<AuthorizeView Context="auth">`, the last child of `div.jn-nav`: the Switch theme row (`button.jn-row`, `aria-label="Switch theme"`, `title="@ThemeTitle"`), the Administration row inside `<AuthorizeView Roles="Admin" Context="adminAuth">` (`a.jn-row href="/settings"`, `Settings` icon), and `<AccountMenu DisplayName=… Initials=… />`.
   - `RailTitle(label) => Rail ? label : null` (a tooltip only when the label is hidden). The theme button keeps `ThemeTitle` always.
   - `ExpandForSearchAsync`: set `_focusSearch = true`, then `await OnExpandSidebar.InvokeAsync()`. `OnAfterRenderAsync`: `if (_focusSearch && !Rail) { _focusSearch = false; try { await _searchInput.FocusAsync(); } catch (JSDisconnectedException) { } catch (JSException) { } }`.
   - Keep `OnSearchKeyDown` and its `forceLoad: RendererInfo.Name != "WebAssembly"` exactly as is.
7. **`TagTreeView.razor`.**
   - New parameters `bool Rail`, `bool TagsOpen`, `EventCallback OnToggleTags`.
   - Every top-level row gets a leading icon and `title="@(Rail ? label : null)"`; drop `jn-leaf` from top-level rows. All notes: `Files` + count. Shared with me: `Users` + count. Trash: `Trash`. Recent: `History`, "Recent", trailing `ChevronRight.jn-row-chevron`.
   - Recent: `aria-expanded="@(open && !Rail ? "true" : "false")"`, list rendered only when `open && !Rail`, `hidden="@(!open || Rail)"`; keep the `h2`, ids and `role="list"`. The click still calls `OnToggle(RecentKey)` and `MainLayout` decides between rail behaviour and toggling.
   - **New Tags group** replacing the separate "All tags" link and the loose folder list. Inside the existing `<AuthorizeView>`, after Recent, always rendered for a signed-in user (even with no tags). Heading `h2.jn-nav-group-heading` > `button.jn-row` with `aria-expanded="@(TagsOpen && !Rail ? "true" : "false")"`, `aria-controls="jn-nav-tags"`, `title="@(Rail ? "Tags" : null)"`, containing the `Tags` icon, `span.jn-row-name` "Tags" and a trailing chevron. Body `div#jn-nav-tags.jn-kids role="group" aria-label="Tags"`, rendered only when `TagsOpen && !Rail`, containing the "All tags" `NavLink` first (exact name kept), then the root folders, then Untagged. Folder and note markup, chevrons, `aria-expanded`, ids and `@key` as today; folder rows stay toggles.
   - Anonymous rows outside `AuthorizeView` (All notes, Shared with me, Trash) unchanged.
8. **`AccountMenu.razor`.** Remove `InRibbon`, the disclosure variant, `_open` and the theme parameters. One `PopoverMenu`: `TriggerClass="jn-row jn-account-toggle"`, `AriaLabel="Account menu"`, `TriggerTitle="@DisplayName"`, `Placement="right-end"`, `MenuClass="jn-account-menu"`, trigger content `<span class="jn-avatar">@Initials</span><span class="jn-row-name jn-account-name">@DisplayName</span>`, menu content as today (header, My account, nested admin Administration item, the sign-out `<form method="post" action="/logout">`). Keep both `AuthorizeView` contexts. Update the comment. Update both call sites (`NavMenu`, `MainLayout`).

### Phase C: CSS (`wwwroot/css/shell.css`)

9. **Grid.** `.jn-shell { --jn-left-column: var(--left-w); grid-template-columns: var(--jn-left-column) minmax(0,1fr) var(--jn-right-column); }`. `.jn-sidebar` column 1, `.jn-main` column 2, `.jn-status` `2 / -1`, wide `.jn-right` column 3. Delete `.jn-no-left`, `.jn-ribbon` and the narrow `.jn-ribbon { display:none }`. Update the header comment.
10. **Rows with icons.** `.jn-row` gets `gap: 8px`, `> .jn-svg { flex: none }`; trailing `.jn-row-chevron` at the end (`margin-left: auto` or `.jn-row-name { flex: 1 }`); keep the `[aria-expanded="true"] > .jn-row-chevron` rotation; add `.jn-nav-group-heading { margin: 0; font: inherit; }` shared with `.jn-nav-recent-heading`; give `.jn-nav-new` and the search icon button the row look; keep the vault logo sizing rule.
11. **Footer.** `.jn-sidebar-foot { flex: none; display: flex; flex-direction: column; gap: 2px; padding: 6px 8px; border-top: 1px solid var(--border); }`; `.jn-account-toggle` is a `.jn-row` with `min-height: 36px`. Delete the dead rules `.jn-account`, `.jn-account-row`, `.jn-chevron`, `.jn-account-link`, `.jn-signout` (verify with grep that nothing else uses them); keep `.jn-account-menu` and `.jn-account-name` (ellipsis).
12. **Rail** (inside `@media not all and (max-width: 900px)` so it never touches the overlay): `.jn-shell.jn-rail { --jn-left-column: var(--rail-w); }`. In `.jn-shell.jn-rail .jn-sidebar`: hide `.jn-row-name`, `.jn-row-chevron` **visually but keep them in the accessibility tree** (the `.jn-visually-hidden` declarations: absolute, 1px, `clip-path: inset(50%)`; **not** `display: none`, so links named by their text keep their names); `.jn-version`, `.jn-count`, `.jn-vault-name` may be `display: none`; `.jn-row { justify-content: center; padding: 0; width: 36px; min-height: 32px; margin-inline: auto; position: relative; }`; `.jn-tree { padding: 0 4px 12px; overflow-x: hidden; }`; `.jn-vault { justify-content: center; padding: 0; }`; `.jn-sidebar-foot { align-items: center; padding: 6px 4px; }`. The active-page highlight stays visible.
13. **Narrow** (`max-width: 900px`): overlay rules stay. `.jn-desktop-only` already hides the sidebar toggle. The existing `.jn-row, .jn-icon-btn { min-height: 40px }` covers the footer rows. Verify the account popover sits above the scrim.
14. **`prefers-reduced-motion`:** drop `.jn-chevron`, keep `.jn-row-chevron`.

### Phase D: Tests and docs

15. Update and add UI tests and ApiTests (below).
16. **CLAUDE.md**, sections to edit:
    - **Sidebar (`NavMenu.razor`)**: shell bullet (no ribbon; grid is sidebar | main | right; rail class `jn-rail`, `Rail = _leftCollapsed && !_mobileNavOpen`, 48px `--rail-w`, expanded 308px kept for tab capacity; toggle in the sidebar header; skip link sentence); account widget bullet (one `PopoverMenu` in the sidebar footer at every width, no disclosure variant, no `InRibbon`); order bullet (new order and icons, the Tags group with `TagsCollapsed` open by default and "All tags" inside, footer contents); New note bullet (one row); a new "Rail" bullet (group icon in the rail expands the sidebar and opens the group, never closes; search icon expands and focuses the input; `title` only in the rail; labels visually hidden, not removed).
    - **Tabs and workspace**: left flag is now rail vs expanded, plus `TagsCollapsed` (optional JSON property, version still 1); tab-capacity numbers re-checked for the rail.
    - **Render-mode split**: `NavMenu` joins the dual-mode components that use JS interop and keeps a guard.
    - **Theme**: Switch theme button is in the sidebar footer at every width.
    - **Personal account settings and administration**: "the ribbon's gear" becomes "the sidebar footer's Administration row".
    - **Tests**: Selectors bullet drops "the ribbon repeats the sidebar's link names"; Covers list swaps "every ribbon action on a narrow screen" for the rail tests.
    - **CSS**: the `shell.css` description mentions the rail; `tokens.css` `--rail-w`.
17. **User docs:** `docs/README.md:27`, `docs/authentication.md:5,12` ("bottom of the left ribbon" becomes "bottom of the sidebar").
18. **Comments:** `Pages/Account.razor:160`, `wwwroot/js/theme.js:28` (ribbon becomes sidebar).

## Tests to add or update

**ApiTests: `WorkspaceStorageTests.cs`**
- Round trip keeps `TagsCollapsed = true`.
- Version-1 JSON without `tagsCollapsed` (`{"version":1,"leftCollapsed":true,"expandedFolders":[],"tabs":[]}`) parses with `LeftCollapsed == true`, `TagsCollapsed == false`.
- Existing "unreadable is Empty" cases pass unchanged.

**UiTests helpers (`Infrastructure/Ui.cs`)**
- `SidebarToggle(page)`: button named "Toggle left sidebar", exact.
- `ExpectRailAsync(page, bool rail)`: `.jn-shell` has/hasn't `jn-rail`, toggle `aria-expanded`, `.jn-sidebar` width (≤ 52 vs ≥ 250).
- `AccountToggle(page)`: `.jn-sidebar .jn-account-toggle`.
- Update `Sidebar`'s summary; `NewNoteButton` unchanged (still exactly one link, in rail and expanded).

**Existing tests to update**
- `AccountTests.cs` (41, 84, 98, 105) and `RenderModeBoundaryTests.cs:36`: `.jn-ribbon .jn-account-toggle` becomes `Ui.AccountToggle`.
- `ShellTests.Account_menu_is_keyboard_operable`: new selector. `ShellTests` 150–151: after the toggle, `ExpectRailAsync(true)` instead of hidden.
- `ThemeTests.cs` (39, 116) and `WorkspaceTests.A_full_load_focuses_the_page_heading:386`: `.jn-ribbon` becomes `Ui.Sidebar(page)`; rename `System_follows_the_OS_then_the_ribbon_choice_persists` to `…_sidebar_choice_persists`.
- `WorkspaceTests`: `A_reload_restores_sidebars_folders_and_tabs` (after reload `ExpectRailAsync(true)`, then expand before asserting a folder's `aria-expanded`); `A_collapsed_sidebar_never_flashes_open` (observer selector `.jn-shell:not(.jn-rail) .jn-sidebar`, rail checks); `Sign_out_clears_the_workspace` (wide via `Ui.AccountToggle` + `Ui.MenuItem("Sign out")`; narrow: open the overlay first; after re-sign-in `ExpectRailAsync(false)`); `Corrupt_or_unavailable_storage_is_harmless` and `A_workspace_that_could_not_be_read_is_not_overwritten` (rail checks); update the `ToggleAsync` comment. Re-check any tab-capacity assertion made with the sidebar collapsed (rail is now 48px).
- `NotePageTests.Every_ribbon_action_is_reachable_on_a_narrow_screen` becomes `Every_sidebar_action_is_reachable_on_a_narrow_screen`: `.jn-ribbon` count 0; in the overlay New note, All notes, Shared with me, Trash, the Tags heading, Switch theme and Administration are visible; the account toggle opens a menu with My account, Administration, Sign out; touch targets ≥ 40×40; drop the `.jn-account` count assertion.
- `AgentAccessTests.cs:211`: comment only.

**New `tests/JNotes.UiTests/SidebarTests.cs`** (1280×800 unless noted)
1. `There_is_no_ribbon_and_each_row_has_an_icon_and_label`.
2. `The_rail_keeps_every_destination_with_tooltips` (collapse; All notes / Shared with me / Trash / New note visible by role+name with `title`; label text not visible; Trash icon navigates and the sidebar stays a rail; reload keeps the rail).
3. `A_group_icon_in_the_rail_expands_the_sidebar_and_opens_the_group` (Recent: expands, `aria-expanded="true"`, note link visible, Recent button focused; then Tags: expands, seeded tag folder visible; reload keeps it).
4. `The_rail_search_icon_expands_and_focuses_search` (then type + Enter lands on `/?q=`).
5. `The_tags_group_collapses_and_is_remembered`.
6. `The_rail_works_in_the_Administration_circuit` (on `/settings`: collapse, Recent icon expands; skip link still the first focusable element and "Toggle left sidebar" the next Tab stop).
7. `A_narrow_overlay_ignores_the_desktop_rail` (collapse at 1280, resize to 800, open the overlay: labels visible, toggle hidden, Tags click closes Tags; Escape and resize back: still a rail).

**Core tests:** no change.

## Manual verification (for the tester)

- Setup: `jnotes-debug-db` running (never recreate it). `dotnet build JNotes.slnx`, `dotnet format JNotes.slnx --verify-no-changes`, `dotnet test JNotes.slnx` (ApiTests green), `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests` (whole suite green, including `SidebarTests`, `WorkspaceTests`, `ShellTests`, `NoteTabsTests`, `AccountTests`).
- Run the app against a throwaway database and folder (`POSTGRES_DB=jnotes_scratch_sidebar`, `NOTES_PATH` under the scratchpad), never the user's real ones. Create the admin at `/setup`, a few notes with nested tags (`a/b`), and a Member user.
- Checks: (1) wide, dark theme: one sidebar with header, New note, Search, All notes, Shared with me, Recent, Tags, Trash, version, footer; no ribbon column. (2) header toggle gives a 48px rail with tooltips, active icon highlighted, sensible Tab order with visible focus. (3) in the rail: Recent/Tags expand the sidebar and open the group, Search expands and focuses the input, Trash navigates and stays a rail. (4) reload restores rail state, folders, Tags state and tabs with no flash of an expanded sidebar. (5) avatar menu opens to the right in both states; My account, Administration, Sign out work. (6) `/settings` circuit: same sidebar, toggle, rail group expand, theme switch and account menu work; All notes force-loads the WASM UI. (7) 800px: "Open sidebar" opens the labelled overlay, scrim/Escape/navigation close it, footer targets ≥ 40px, rail state survives resizing back. (8) light theme contrast. (9) Member sees no Administration row or menu item. (10) tab strip at 1280px on a note page still fits about 5 tabs with the sidebar expanded.

## Risks and edge cases

- **Tab-capacity drift:** the expanded width (308px) and rail width (48px) feed the "5 / 8 tabs" numbers in CLAUDE.md and `NoteTabsTests`. The rail is 4px wider than the old ribbon-only layout; check any collapsed-state assertion.
- **Labels must stay in the accessibility tree in the rail:** visually-hidden technique, not `display: none`; rows `position: relative`.
- **`Rail` is tied to `_mobileNavOpen`:** a window resized from narrow to wide with the overlay open shows the expanded sidebar until the next navigation closes it; acceptable under the "no viewport detection" rule.
- **The Tags group adds an indentation level:** check deep tags still fit in 308px with ellipsis.
- **Focus retention when expanding from the rail** relies on Blazor keeping the same `<button>`; don't render different elements for rail and expanded rows (except the search icon, which moves focus explicitly).
- **`NavMenu` now calls JS (`FocusAsync`):** needs the `JSDisconnectedException`/`JSException` guard because it also runs in the `/settings` circuit.
- **Account popover inside the fixed narrow overlay:** top layer, not covered by the scrim; `ui.js` flips it left when needed; Sign out's workspace-clearing listener is delegated, so it still fires.
- **Anonymous NotFound/Error pages:** All notes, Shared with me and Trash still render; Tags, Recent, New note, Search and the footer are inside `AuthorizeView`. "All tags" becomes signed-in-only (harmless).
- **Call sites:** removing `AccountMenu` parameters must update every caller (`NavMenu`, `MainLayout`).

## Out of scope

- The note tab strip (`NoteTabStrip`, `NoteTabs`, `workspace.js` capacity logic), the right sidebar and its toggles, the status bar, and the view header.
- `ui.js` Escape and skip-link behaviour, `theme.js` logic (comment only), `boot.css`, `App.razor`.
- Making tag folder rows links, arrow-key tree navigation or `role="tree"`, new keyboard shortcuts.
- Any server, `/api`, Core, EF or migration change; no new services in the dual-mode components.
- Static-SSR pages (`/login`, `/setup`, `AuthLayout`) must not gain `.jn-shell` or interactive components.
- Bumping `WorkspaceStorage.CurrentVersion` or the localStorage key.
- The standing debug containers (`jnotes-debug-db`, `jnotes-debug-pdf`): never stop, recreate or `down` them.

## Follow-up after review

- The footer's **Administration row is removed**: the account menu already has the item.
- The **version moved to the very bottom** of the sidebar, a strip `--status-h` tall with the status bar's top border so the two line up. The rail keeps the strip and hides the text.
