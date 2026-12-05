# Plan: Obsidian shell (tag tree, Source/Reading note page, right sidebar, status bar, per-user theme)

## Goal
On top of the MudBlazor-free UI from `1-remove-mudblazor.md`, the app gets the Obsidian-style shell from `docs/plans/obsidian-ui/design.md` / `mockup.html`:
- A tag tree in the left sidebar ("a/b" nests), plus All notes, Shared with me, Untagged and Trash.
- One note page with a Source/Reading toggle (Ctrl/Cmd+E).
- A view header with breadcrumb and a more menu.
- A right sidebar (outline, details, sharing) and a status bar.
- Dark and light themes that default to the system setting, with a per-user choice stored on the server and no flash on load.

Prerequisite: Plan 1 is merged (tokens, `controls.css`, `shell.css`, `JNotes.Client/Components/*`, `ui.js`, `.jn-shell` marker, ribbon).

## Context found
- **Note pages today.** `src/JNotes.Client/Pages/NoteView.razor` is `/notes/{Id:guid}`. `src/JNotes.Client/Pages/NoteEditor.razor` is `/notes/{Id:guid}/edit` and `/notes/new`. The editor's invariants must be preserved exactly:
  - The two `AutosaveDebouncer`s and `_saveGate`, `SwapNoteAsync` with `_noteGeneration`, and `_accessLost`.
  - The `NavigationLock` (`ConfirmLeaveAsync`, `ConfirmExternal`, `IsRoute`, the `/login` exception, `ResetDraft` and `_draftVersion`).
  - `editor-lifecycle.js` `FlushPendingAsync`, the `DisposeAsync` flush, the owner/recipient adoption rules in `SaveNowAsync`, and the Read-recipient redirect in `LoadNoteAsync`.
- **Routing facts that drive the design.**
  - The router reuses the page instance when the component type is unchanged (CLAUDE.md relies on this for `/notes/{id}/edit` and `/notes/new`).
  - When every parameter is a known-immutable type and unchanged (a `Guid`), `SetParametersAsync` is **not** called. Moving from `/notes/{id}` to `/notes/{id}/edit` with the same `Id` therefore needs a `LocationChanged` handler to notice the mode change.
- **`TextNoteEditor.razor`** owns the toolbar, textarea, paste and upload, and today a split preview (`_showPreview`).
- **`MarkdownPreview.razor`** renders `IMarkdownRenderer.RenderToHtml(markdown[, noteId])` as a `MarkupString` and runs `mermaid-preview.js` after every render.
- **Markdown.** `src/JNotes.Markdown/MarkdownRenderer.cs`:
  - `Pipeline` is `CreateBaseBuilder()` plus `ImageLinkMarkdownExtension`. `BasePipeline` is `CreateBaseBuilder().Build()`.
  - `CreateBaseBuilder()` is shared with `src/JNotes.Core/Serialization/PdfMarkdownRenderer.cs` (`MarkdownRenderer.CreateBaseBuilder().Build()`), so anything UI-only must **not** go into `CreateBaseBuilder()`.
  - `IMarkdownRenderer` has one implementation.
  - Extensions use `DocumentProcessed` walks (`ImageLinkMarkdownExtension`), and `Setup(MarkdownPipeline, Markdig.Renderers.IMarkdownRenderer)` must be fully qualified.
- **Tags.**
  - `TagList.ParseInput` splits only on commas, so `/` survives tag input.
  - `AutoTagNormalizer.NormalizeOne` keeps interior `/` (it only trims `-`, `.`, `/` at the ends), so the auto-tagger can produce nested tags.
  - YAML front matter stores tags as a `List<string>`, so `/` is a plain scalar.
  - Search matches tags with `ILIKE` over `NoteIndexTags`.
  - Tags are case-sensitive in storage (`NoteIndexUserTags` key, exact `Tag` filter) but de-duplicated case-insensitively per note (`TagList.AddTags`).
- **Listing.**
  - `INoteService.ListAsync(new NoteSearchQuery())` returns every own and shared note as `NoteSummary` (`Id`, `Title`, `Tags`, `UpdatedAt`, `SharedWithMe`, `OutgoingShareCount`, `OwnerUserId`), with no body, ordered by `UpdatedAt` descending.
  - `NoteList.razor` already loads it unbounded.
  - `MainLayout` loads `ListAsync(new NoteSearchQuery(Limit: 10))` on every `LocationChanged` for Recent.
  - `INoteService` is dual-mode (Core in the circuit, `HttpNoteService` in WASM).
- **Theme.**
  - `src/JNotes.Web/Components/App.razor` emits a literal `<html lang="en" data-theme="dark">` and has the `HttpContext` cascading parameter.
  - `mermaid-preview.js` `currentTheme()` maps `data-theme === 'dark'` to `'dark'` and anything else to `'default'` (light), and a `MutationObserver` re-renders on change. It already supports light.
  - The PDF is independent (`note-pdf.css`, `theme: 'default'`).
  - `src/JNotes.Core/Data/UserSetting.cs` is a `(UserId, Key, Value)` table already in the `InitialCreate` baseline with a cascade FK. `JNotesDbContext` lines 73–80. **No migration is needed.**
  - `ISettingsService` / `SettingsService` (`src/JNotes.Core/Settings/`) is the typed settings front. The test double is `tests/JNotes.Tests/TestDoubles/StubSettingsService.cs`.
  - Stale `UserSettings` rows with `Key = 'Theme'` may exist from the removed toggle (see `docs/plans/remove-dark-mode-toggle.md`).
- **API conventions.**
  - Endpoints live in `src/JNotes.Web/Api/AccountEndpoints.cs`, URL constants in `src/JNotes.Contracts/Api/ApiRoutes.cs`, DTOs in `ApiDtos.cs`, and every DTO needs a `[JsonSerializable]` entry in `JNotesJsonContext.cs`.
  - Validation uses `ApiResults.Validation` with an `Enum.IsDefined` check, as in `NoteEndpoints.cs` line 72.
  - Antiforgery is automatic for every non-GET in the `/api` group.
  - `tests/JNotes.ApiTests/ApiAuthTests.cs` enumerates routes and **forbids the literal segments** `admin`, `users`, `settings`, `reconcile`, `rescan` and `cleanup`, so the theme route must not contain "settings".
  - `MyAccount` (`src/JNotes.Contracts/Users/MyAccount.cs`) is built in `src/JNotes.Core/Users/AccountService.cs` and used in `HttpAccountService`, `CoreServicesFixture` and `AccountServiceTests`.
- **Dual-mode rule.**
  - The layout may inject only services registered on both sides.
  - Any JS interop in the layout needs a `JSDisconnectedException` guard.
  - Cross-mode `NavigateTo` needs `forceLoad: RendererInfo.Name != "WebAssembly"`. Plain `href`s are fine.
  - `Microsoft.AspNetCore.Components.Sections` (`SectionOutlet`/`SectionContent`) is framework-only (no DI) and works within one renderer root, which is where the layout and page live.
- **Plan 1 artefacts relied on:**
  - `PopoverMenu` (`[popover]`, `role=menuitem`, `ui.js` closes on item click), `Dialog`, `ConfirmDialog` and `Combobox` in `JNotes.Client/Components/`.
  - `IconName` (already includes `PanelRight`, `Ellipsis`, `Pencil`, `BookOpen`, `Moon`, `Sun`, `ChevronsDownUp`, `ChevronRight`).
  - `Ui.Sidebar`/`Ui.NewNoteButton` test helpers.
- **Tests that break by design:**
  - `EditorTests` ("Close" link).
  - `CreateNoteTests` (`.note-editor-preview` asserts while editing a draft; Save; "All notes").
  - `SharingTests` ("Share" / "Shared with 1" buttons, `.jn-meta`).
  - `TrashTests` (Delete button and "Delete" confirm).
  - `PdfExportTests` (Export PDF link role).
  - `LegacyChecklistTests` (`.note-view`, `.jn-meta`).
  - `SessionLossTests` ("Edit" link; still a link, see step 25).

## Steps

### Phase A: Pure building blocks (no UI change; builds; unit tests)

1. **`src/JNotes.Contracts/Notes/TagTree.cs` (new, pure static, no clock or I/O, like `NoteGrouping`).**
   - Records:
     - `TagTreeNode(string Key, string Label, string Path, IReadOnlyList<TagTreeNode> Children, IReadOnlyList<NoteSummary> Notes, int Count)`
     - `TagTreeResult(IReadOnlyList<TagTreeNode> Roots, IReadOnlyList<NoteSummary> Untagged, int AllCount, int SharedCount)`
   - `public static TagTreeResult Build(IReadOnlyList<NoteSummary> notes)`. Rules (each is a unit test):
     - Split each tag on `/`, trim the segments and drop empty ones (`"a//b"` becomes `a/b`; `"/a/"` becomes `a`). A tag with no segments is ignored.
     - Segments group **case-insensitively** (`StringComparer.OrdinalIgnoreCase` keys). The label is the spelling used by the most notes; ties go to the ordinal-first spelling.
     - A note appears under every one of its tags, and only at that tag's own node (a note tagged `home/renovation` is listed under home > renovation, not directly under home).
     - `Count` is the number of **distinct** notes in the subtree (a note under `home/a` and `home/b` counts once for `home`).
     - Notes with no usable tag go to `Untagged`.
     - Folders sort by label (`OrdinalIgnoreCase`). Notes inside a node sort by title (`StringComparer.CurrentCultureIgnoreCase`), empty titles last as "Untitled".
     - `AllCount = notes.Count`. `SharedCount = notes.Count(n => n.SharedWithMe is not null)`.
     - Shared notes are included with the owner's tags (see Open questions).
     - `Path` is the canonical `seg1/seg2` built from the labels, used for breadcrumbs.
   - Also add `public static IReadOnlyList<string> PathSegments(string tag)`, the same splitting, for the breadcrumb.
2. **`src/JNotes.Contracts/Notes/NoteText.cs` (new, pure).** `public static int CountWords(string? text)`: whitespace-separated tokens (`char.IsWhiteSpace`), 0 for null or blank.
3. **`src/JNotes.Contracts/Users/ThemePreference.cs` (new).** `public enum ThemePreference { System, Light, Dark }`. Serialized as a string by `JNotesJsonContext`'s `UseStringEnumConverter`.
4. **Markdown heading anchors (UI pipeline only; PDF untouched).**
   - New `src/JNotes.Markdown/MarkdownHeading.cs`: `public sealed record MarkdownHeading(int Level, string Text, string Id, int Line)`.
   - New `src/JNotes.Markdown/HeadingIdMarkdownExtension.cs`: a `DocumentProcessed` walk over `document.Descendants<HeadingBlock>()` in order that sets `heading.GetAttributes().Id = HeadingIds.For(index)`, where `HeadingIds.For(i) => $"jn-h-{i}"`.
     - Ids never contain user text, so they can't clobber DOM ids (`blazor-error-ui`) and need no slugging.
     - Write `Setup(MarkdownPipeline, Markdig.Renderers.IMarkdownRenderer)` **fully qualified** (the gotcha in CLAUDE.md).
   - `IMarkdownRenderer` gets `IReadOnlyList<MarkdownHeading> ExtractHeadings(string markdown);`.
     - Implement it in `MarkdownRenderer` by `Markdig.Markdown.Parse(markdown, BasePipeline)` and walking `HeadingBlock`s in the same order.
     - `Text` is the plain inline text: concatenate `LiteralInline.Content`, `CodeInline.Content` and recurse into `ContainerInline`s. It is **never** HTML; Blazor escapes it when rendering.
     - `Line` is `heading.Line` (0-based body line).
   - In `MarkdownRenderer`, add `.Use<HeadingIdMarkdownExtension>()` to `Pipeline` **and** to the pipeline used by `RenderToHtml(markdown, noteId)`. Replace `BasePipeline` with a private `UiBasePipeline = CreateBaseBuilder().Use<HeadingIdMarkdownExtension>().Build()`; keep a heading-id-free `CreateBaseBuilder()`.
   - **Do not** touch `CreateBaseBuilder()`, `DisableHtml()`, `MermaidMarkdownExtension` or `PdfMarkdownRenderer`.
5. **Unit tests (Phase A):**
   - `tests/JNotes.Tests/Notes/TagTreeTests.cs`: every rule in step 1, including a "Work"/"work" merge, `a//b`, multi-tag count de-dup, Untagged, shared counts and sort order.
   - `tests/JNotes.Tests/Notes/NoteTextTests.cs`.
   - `tests/JNotes.Tests/Serialization/MarkdownRendererTests.cs`: headings get `id="jn-h-0"`, … in order, in both `RenderToHtml` overloads. `ExtractHeadings` returns matching ids, levels, plain text (`## A *b* \`c\`` gives "A b c") and lines. A heading containing `<script>` still renders escaped with only the `jn-h-n` id.
   - `PdfMarkdownRendererTests`: the PDF output has **no** `id="jn-h-` (proves the base builder is untouched).
6. **Verify Phase A:** `dotnet build JNotes.slnx`, `dotnet format JNotes.slnx --verify-no-changes`, `dotnet test tests/JNotes.Tests`.

### Phase B: Theme persistence back end (no UI yet; builds; Api and Core tests)

7. **`src/JNotes.Core/Settings/ISettingsService.cs` and `SettingsService.cs`.**
   - Add `Task<ThemePreference> GetUserThemeAsync(Guid userId, CancellationToken)` and `Task SetUserThemeAsync(Guid userId, ThemePreference theme, CancellationToken)`. Explicit `userId`, because `App.razor` reads it from claims without `ICurrentUserContext`.
   - Store in `db.UserSettings` under a **new** key `private const string ThemeKey = "ThemePreference";`, with the value `theme.ToString()`. Upsert by `FindAsync([userId, ThemeKey])`.
   - Read with `Enum.TryParse(ignoreCase: true)` and `Enum.IsDefined`, else `System`.
   - The new key deliberately ignores stale `'Theme'` rows, so everyone starts on System.
   - The existing `UserSettings` cascade covers user deletion.
8. **`tests/JNotes.Tests/TestDoubles/StubSettingsService.cs`.** Implement both members with an in-memory dictionary (required to compile).
9. **`src/JNotes.Contracts/Users/MyAccount.cs`.** Append a positional parameter `ThemePreference Theme`. Update the constructor calls in `src/JNotes.Core/Users/AccountService.cs` (inject `ISettingsService`; `await settings.GetUserThemeAsync(user.Id, ct)`) and in any test that builds `MyAccount` (grep `new MyAccount(`).
10. **`src/JNotes.Contracts/Users/IAccountService.cs`.** Add `Task SetMyThemeAsync(ThemePreference theme, CancellationToken cancellationToken = default);`. Core's `AccountService` implements it with `settings.SetUserThemeAsync(currentUser.UserId, theme, ct)`, throwing `ArgumentOutOfRangeException` for an undefined value.
11. **Contracts API.**
    - `ApiDtos.cs`: `public sealed record SetThemeRequest(ThemePreference Theme);`
    - `JNotesJsonContext.cs`: `[JsonSerializable(typeof(SetThemeRequest))]`.
    - `ApiRoutes.cs`: `public const string AccountTheme = "api/account/theme";`. The literal "theme" passes the forbidden-segment test.
12. **`src/JNotes.Web/Api/AccountEndpoints.cs`.** `api.MapPut("/account/theme", async (SetThemeRequest request, IAccountService account, CancellationToken ct) => …)`:
    - `!Enum.IsDefined(request.Theme)` returns `ApiResults.Validation("Unknown theme.")`.
    - Otherwise call `SetMyThemeAsync`, then `Results.NoContent()`.
13. **`src/JNotes.Client/Api/HttpAccountService.cs`.** `SetMyThemeAsync` uses `api.SendJsonAsync(HttpMethod.Put, ApiRoutes.AccountTheme, new SetThemeRequest(theme), JNotesJsonContext.Default.SetThemeRequest, cancellationToken: ct)`.
14. **Tests (Phase B):**
    - `tests/JNotes.ApiTests/AccountApiTests.cs`:
      - The default `GET /api/account` returns `"theme":"System"`.
      - `PUT /api/account/theme {"theme":"Dark"}` returns 204, and GET then shows Dark.
      - `{"theme":7}` returns 400 `validation`.
      - Without the CSRF header it returns 400 `antiforgery` (also covered automatically by the route enumeration).
      - Alice's choice doesn't change Bob's.
    - Add `"PUT /api/account/theme"` to `expected` in `ApiAuthTests.Api_endpoint_enumeration_finds_the_expected_routes`.
    - `ClientContractTests`: `HttpAccountService.SetMyThemeAsync` round-trip.
    - `tests/JNotes.Tests/Integration/AccountServiceTests.cs`: per-user isolation, and an unknown stored value reads as System.
    - `tests/JNotes.Tests/Contracts/JsonContractTests.cs`: round-trip `SetThemeRequest` and `MyAccount` with `Theme`.
15. **EF check:** `dotnet tool restore && dotnet ef migrations has-pending-model-changes --project src/JNotes.Core --startup-project src/JNotes.Core` must report no changes. Do **not** add a migration (the CLAUDE.md baseline rule).
16. **Verify Phase B:** build, format, `dotnet test tests/JNotes.Tests`, `dotnet test tests/JNotes.ApiTests`.

### Phase C: Theme front end (no flash; works on static SSR, WASM and the /settings circuit)

17. **`src/JNotes.Web/wwwroot/js/theme.js` (new classic script).** A synchronous IIFE, no module:
    - Read `document.documentElement.dataset.themePref` (`system` / `light` / `dark`).
    - Resolve `system` with `matchMedia('(prefers-color-scheme: dark)')`.
    - Set `dataset.theme` to `dark` or `light`.
    - Listen for media-query `change` events while the preference is `system`.
    - Expose `window.jnotesTheme = { apply(pref), resolved() }`. `apply` updates both attributes. `mermaid-preview.js`'s observer then re-renders diagrams.
18. **`src/JNotes.Web/Components/App.razor`.**
    - Inject `ISettingsService` and `ILogger<App>`.
    - In `OnInitializedAsync`: if `HttpContext.User.Identity?.IsAuthenticated == true`, the path is not `/Error`, and `ClaimTypes.NameIdentifier` parses as a `Guid`, then `_pref = await GetUserThemeAsync(id)`. Wrap it in `try/catch (Exception)`, logging a Warning and falling back to `System`, so a database outage can never break the error page.
    - Anonymous requests (`/login`, `/setup`) use `System`.
    - Render `<html lang="en" data-theme-pref="@_pref.ToString().ToLowerInvariant()" data-theme="@(_pref == ThemePreference.Light ? "light" : "dark")">`. The server default `dark` is the no-JS fallback.
    - Add `<meta name="color-scheme" content="dark light" />` and, **first in `<head>` after `<base>`**, `<script src="@Assets["js/theme.js"]"></script>`. It runs before any stylesheet or body paint, so there is no flash.
    - Replace the old `data-theme` comment.
    - `<html>` is outside every interactive root, so Blazor never resets these attributes.
19. **`src/JNotes.Client/Layout/MainLayout.razor` (dual-mode).**
    - Keep `MyAccount` from `GetMyAccountAsync` in a field (`_me`).
    - Add a ribbon theme button above Administration: `jn-icon-btn`, `aria-label="Switch theme"`, title "Switch to light theme"/"Switch to dark theme", `SvgIcon Moon` or `Sun` by resolved theme. `OnClick = ToggleThemeAsync`:
      1. `var resolved = await JS.InvokeAsync<string>("jnotesTheme.resolved")`.
      2. `next = resolved == "dark" ? Light : Dark`.
      3. `await JS.InvokeVoidAsync("jnotesTheme.apply", next.ToString().ToLowerInvariant())`. Instant, no round-trip.
      4. `await AccountService.SetMyThemeAsync(next)`.
    - Inject `IJSRuntime`, which is registered on both sides.
    - Catch `JSDisconnectedException`, catch `ApiException { IsUnauthorized: true }` silently, and log other exceptions at Warning (the theme stays applied for this page).
    - Add the same button to the mobile account section in `AccountMenu`'s sidebar variant, so theme stays reachable below 900px. Pass an `EventCallback OnToggleTheme` and the current icon in from `MainLayout`; `AccountMenu` still injects nothing.
20. **`src/JNotes.Client/Pages/Account.razor`.** Add an "Appearance" setting row with a `<fieldset>` and three radios ("Match system", "Light", "Dark"; `name="theme"`). On change: `jnotesTheme.apply(...)`, then `SetMyThemeAsync`. On failure show the error `<Alert>`. WASM-only, so no disconnect guard is needed.
21. **`src/JNotes.Web/wwwroot/js/mermaid-preview.js`.** Comment only (lines 99–100): the theme now follows the user's choice through `data-theme`. No logic change.
22. **UI tests (Phase C):** new `tests/JNotes.UiTests/ThemeTests.cs`, on a throwaway user created like `AccountTests.CreateUserAsync`, so `admin` and `bob` stay on System:
    - `System_follows_the_OS_then_the_ribbon_choice_persists`:
      1. `Page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light })`, sign in.
      2. Expect `html[data-theme=light]`.
      3. Click "Switch theme" and expect `dark`.
      4. Reload and expect `dark` immediately after `GotoAsync` (assert before `.jn-shell` appears, which proves no flash).
      5. Open `/settings`? No: the user is a Member, so open `/account` and expect the "Dark" radio checked.
    - `Login_page_follows_the_OS`: anonymous, `EmulateMediaAsync(Dark)`, then `/login` has `data-theme=dark`; Light gives `light`.
    - `Admin_theme_toggle_works_in_the_circuit`: a throwaway admin on `/settings` clicks "Switch theme", and the attribute flips with no server error log. Create the admin through `IUserRepository` with `UserRole.Admin`.
23. **Verify Phase C:**
    - Build and format.
    - `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests --filter "FullyQualifiedName~ThemeTests|FullyQualifiedName~AccountTests"`.
    - Manually: a mermaid diagram re-renders in the light theme on toggle without a reload.

### Phase D: Shell extensions (outlets, right column, status bar, tag tree; builds)

24. **`src/JNotes.Client/Layout/ShellSections.cs` (new).** Constants `Crumb = "jn-crumb"`, `ViewActions = "jn-view-actions"`, `RightSidebar = "jn-right"`, `Status = "jn-status"`. Add `@using Microsoft.AspNetCore.Components.Sections` to both `_Imports.razor` files.
25. **`MainLayout.razor`: shell grid.** Follow the mockup's `.app`. Everything stays dual-mode, with no new DI.
    - **View header:** `<header class="jn-view-header">`, which replaces Plan 1's `.jn-mobile-bar`. Contents:
      - Mobile-only left button (`aria-label="Open sidebar"`).
      - `<div class="jn-crumb"><SectionOutlet SectionName="@ShellSections.Crumb" /></div>`.
      - `<SectionOutlet SectionName="@ShellSections.ViewActions" />`.
      - Two right-toggle buttons: `.jn-desktop-only`, `aria-label="Toggle right sidebar"`, `aria-pressed`, toggles `_rightCollapsed`; and `.jn-mobile-only`, same label, toggles `_mobileRightOpen`.
    - **Right sidebar:** `<aside class="jn-right" aria-label="Note details"><SectionOutlet SectionName="@ShellSections.RightSidebar" /></aside>` (no whitespace inside).
    - **Status bar:** `<footer class="jn-status"><SectionOutlet SectionName="@ShellSections.Status" /></footer>`.
    - Classes on `.jn-shell`: `jn-no-right` when `_rightCollapsed`, `jn-m-right` when `_mobileRightOpen`.
    - `LocationChanged` closes both mobile overlays. Escape closes them.
    - CSS in `shell.css`:
      - `.jn-shell:has(.jn-right-panels)` adds the `--right-w` column (pages wrap their right content in `.jn-right-panels`); without it, or with `.jn-no-right`, the column is 0 and the right toggles are `display:none`.
      - The status bar spans main and right (mockup `.status`).
      - Below 900px, `.jn-right` is a fixed overlay from the right with the shared scrim (mockup `@media`).
      - Use `100dvh` and `min-height: 0` on the scroll areas.
26. **`src/JNotes.Client/Layout/NoteTreeRefresher.cs` (new, plain class, not DI).** It has `public Func<Task>? Refresh { get; set; }` and `public Task RequestAsync() => Refresh?.Invoke() ?? Task.CompletedTask;`.
    - `MainLayout` creates one, sets `Refresh = RefreshTreeAsync`, and wraps `@Body` in `<CascadingValue Value="_treeRefresher" IsFixed="true">`. A cascading value instead of a service keeps the layout's dual-mode DI surface unchanged.
27. **`MainLayout.razor`: tree data.**
    - `_tree` (`TagTreeResult?`) is loaded by `RefreshTreeAsync()` through `NoteService.ListAsync(new NoteSearchQuery(), ct)`, then `TagTree.Build`.
    - It uses the same patterns as `RefreshRecentAsync`: cancel the previous load, re-check authentication, swallow a 401 silently, log other failures at Warning and keep the old tree.
    - Triggers:
      - `OnInitializedAsync` after the account lookup.
      - `_treeRefresher.RequestAsync()` from pages (Phase E).
      - `LocationChanged` when `_treeLoadedAt` is more than 60 s old. This bounds the cost to one full list per minute while browsing and catches other tabs and users.
    - Recent keeps its own cheap `Limit: 10` query on every navigation. Do not merge them: Recent needs body-edit `UpdatedAt` freshness on every navigation.
28. **`src/JNotes.Client/Layout/TagTreeView.razor` (new; injects nothing).**
    - Parameters: `TagTreeResult? Tree`, `IReadOnlyList<NoteSummary>? Recent`, `HashSet<string> Expanded`, `EventCallback<string> OnToggle`.
    - Renders, inside `NavMenu`'s `<nav class="jn-tree">`, in mockup order:
      - All notes (`NavLink` with count `Tree.AllCount`) and Shared with me (count `SharedCount`).
      - A gap, then **Recent** as a folder row (key `"recent"`, collapsed by default) whose children are the old `RecentNotes` links. Keep `.jn-nav-recent-list` on the children container and the `<h2 class="jn-nav-recent-heading">` (visually styled as a row).
      - A gap, then the tag folders recursively. Folder rows are `<button type="button" class="jn-row" aria-expanded=… aria-controls=…>`, with a chevron, label and `.count`. Children are `<div class="jn-kids" role="group" hidden=…>`. Leaf notes are `<NavLink class="jn-row jn-leaf" href="notes/{id}">` (title or "Untitled"), with a `Users` icon when `SharedWithMe` is set.
      - An "Untagged" folder (key `"untagged"`).
      - A gap, then Trash.
    - Only expanded folders render their children, which keeps large trees cheap.
    - Tree semantics: use `role="tree"`/`treeitem` only with full arrow-key support. Otherwise (recommended) keep plain buttons, links and `aria-expanded`, which is accessible without roving focus.
29. **`NavMenu.razor`.**
    - Replace the All notes / Shared / RecentNotes / Trash block with `<TagTreeView …>`.
    - Add the vault header's "Collapse all" icon button (`aria-label="Collapse all"`), which raises `OnCollapseAll`.
    - `MainLayout` owns `_expanded` (`HashSet<string>(StringComparer.OrdinalIgnoreCase)`) and passes it down.
    - Delete `RecentNotes.razor`; its markup moves into `TagTreeView`.
    - Every link stays a plain `href`, so no `NavigateTo` is added. Re-check with `rg -n "NavigateTo\(" src/JNotes.Client/Layout`.
30. **List pages (status bar).** `NoteList.razor`, `SharedWithMe.razor` and `Trash.razor` add `<SectionContent SectionName="@ShellSections.Status"><span>@count notes</span></SectionContent>` (singular for 1) once loaded. `NoteList` shows "N results" when `Query` is set.
31. **UI tests (Phase D):**
    - Update `CreateNoteTests` "Recent" check: Recent is collapsed by default, so first click `Ui.Sidebar(page).GetByRole(AriaRole.Button, new() { Name = "Recent" })`, then use `.jn-nav-recent-list a svg`.
    - New `tests/JNotes.UiTests/TagTreeTests.cs`:
      - `Nested_tags_build_folders_and_open_the_note`: seed a note with tags `["proj/alpha", "Proj/beta"]` (`SeedNoteAsync` takes tags; see `SearchTests`). Expand "proj" (one folder despite the case difference), expand "alpha", click the title, and expect `/notes/{id}`.
      - `A_new_note_appears_in_the_tree_after_save`: create a note with tag `t-<token>` via the UI, Save, and the folder exists without a reload.
      - `Untagged_holds_notes_without_tags`.
32. **Verify Phase D:** build, format, `dotnet test tests/JNotes.Tests`, `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests`. Every class should pass; note pages are still the old ones, and the right column is absent because nothing provides `.jn-right-panels` yet.

### Phase E: One note page with Source/Reading (replaces NoteView and NoteEditor)

33. **Create `src/JNotes.Client/Pages/NotePage.razor` plus code-behind `NotePage.razor.cs` (partial class).**
    - Routes: `@page "/notes/{Id:guid}"`, `@page "/notes/{Id:guid}/edit"`, `@page "/notes/new"`.
    - Attributes and injections: `[Authorize]`, `IAsyncDisposable`, `INoteService`, `INoteSharingService`, `NavigationManager`, `IAppTimeZoneProvider`, `IMarkdownRenderer`, `IJSRuntime`, `ClientSession`. This is a WASM-only page, so these are allowed.
    - **Move the whole `@code` of `NoteEditor.razor` here unchanged** (debouncers, gate, `SwapNoteAsync`, `SaveNowAsync`, `SaveNewAsync`, `ResetDraft`, `ConfirmLeaveAsync`, `IsRoute`, `FlushPendingAsync`, `DisposeAsync`).
    - Merge in `NoteView`'s share state and handlers (`_shares`, `_sharesBusy`, `_sharesVersion`, `_shareError`, `MutateSharesAsync`, `SetShareAsync`, `RemoveShareAsync`, `SearchRecipientsAsync`, `LeaveAsync`) and its trash handler. `TrashAsync` keeps the editor's version, which cancels the debouncers and takes the gate.
    - **Per-note state must not leak between notes.** One page type now serves every note route, so clicking
      another note in the tree reuses the instance in both modes.
      - Key `TextNoteEditor` and `TagInput` on `(_note.Id, _draftVersion)`, so an image upload in flight, its error
        and the textarea's undo history never carry into another note. A mode toggle keeps the same key.
      - On every note swap, reset the share state (`_shares`, `_shareOpen`, `_sharesBusy`, `_shareError`) and
        `_actionError`, as `NoteView.OnParametersSetAsync` does today.
    - **Mode** is `enum NoteMode { Reading, Source }` in a `_mode` field.
      - `ModeFromUri()`: `/notes/new` gives `Source`, a path ending in `/edit` gives `Source`, anything else gives `Reading`.
      - Subscribe to `NavigationManager.LocationChanged` in `OnInitialized` and unsubscribe in `DisposeAsync`. In the handler, `InvokeAsync(() => { _mode = ModeFromUri(); EnforceAccessOnMode(); StateHasChanged(); })`. This is required because same-`Id` route changes don't call `OnParametersSetAsync`.
      - `OnParametersSetAsync`: set `_mode = ModeFromUri()` first. If `!IsNew && _note is { } n && n.Id == Id && !_notFound`, **do not reload**: the instance is reused only for a mode change, and reloading would drop in-memory edits. Otherwise run the existing new-draft or `SwapNoteAsync(LoadNoteAsync)` path.
      - `LoadNoteAsync` loads the note **for every access level**, so the Read-recipient redirect no longer bounces to another component. If `Level == Read && _mode == Source`, call `NavigationManager.NavigateTo($"/notes/{Id}", replace: true)` (same component, via `LocationChanged`). For owners it loads `_shares` as `NoteView` did.
      - `EnforceAccessOnMode()`: a Read recipient (`!_access.CanEditBody`) is forced to `Reading`, with the same replace-navigation if the URL says `/edit`.
    - **Toggle.** `ToggleModeAsync()`:
      - Draft: flip `_mode` in place. The URL stays `/notes/new`; there is no reading route for a draft. The preview renders the in-memory body.
      - Saved note with `CanEditBody`: `NavigationManager.NavigateTo(_mode == Reading ? $"/notes/{Id}/edit" : $"/notes/{Id}")`. This is a push (Back toggles back), and the `LocationChanged` handler flips `_mode`. The `NavigationLock` sees it, and `ConfirmLeaveAsync` returns early for non-drafts.
      - Read recipient: no-op.
    - **Ctrl/Cmd+E.** Extend `src/JNotes.Web/wwwroot/js/editor-lifecycle.js`:
      - `attach` also adds a `keydown` listener on `document`: `(e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey && e.key.toLowerCase() === 'e'` calls `e.preventDefault()` and `dotnetRef.invokeMethodAsync('ToggleModeFromShortcutAsync')`.
      - `detach` removes it.
      - `[JSInvokable] ToggleModeFromShortcutAsync` calls `ToggleModeAsync` (a no-op for Read recipients; the default is still prevented, so Chrome's Ctrl+E search shortcut doesn't fire on note pages).
      - The module is attached for every mode, so `FlushPendingAsync` also covers Reading with edits still pending.
    - **Markup** (the mockup's `.doc`). Sections:
      - **Crumb:** `<SectionContent SectionName="@ShellSections.Crumb">` with `TagTree.PathSegments(_note.Tags.FirstOrDefault() ?? "")` joined with " / " and `<b>@title</b>`, or "New note" for a draft. The first tag is used when a note has several. Plain text, no links (see Open questions).
      - **View actions:** `<SectionContent SectionName="@ShellSections.ViewActions">`.
        - Draft: `Save` (`jn-btn jn-btn-primary`, `OnClick="SaveNewAsync"`), `Discard` (`<a class="jn-btn jn-btn-danger" href="/">`), and the mode toggle button (`aria-label` "Read"/"Edit", `title` "…(Ctrl/Cmd+E)").
        - Saved note with `CanEditBody`: the toggle is an **anchor**, `<a class="jn-icon-btn" href="/notes/{id}/edit" aria-label="Edit" title="Edit (Ctrl/Cmd+E)">` (Pencil) in Reading and `<a … href="/notes/{id}" aria-label="Read" title="Read (Ctrl/Cmd+E)">` (BookOpen) in Source. An anchor keeps `GetByRole(Link, "Edit")` and deep links working.
        - Then `<PopoverMenu TriggerClass="jn-icon-btn" AriaLabel="More actions" Placement="bottom-end">` with these items:
          - Owner: `Share` (button, opens the share dialog), `Export PDF` (`<a role="menuitem" href="/notes/{id}/pdf" target="_blank" rel="noopener">`, only if `Session.Current.PdfExportEnabled`), separator, `Move to Trash` (danger).
          - Edit or Read recipient: `Export PDF` (if enabled), separator, `Leave` (danger).
      - **Body (`.doc`):**
        - Reading: `<h1 class="jn-note-title">` (title or "Untitled note"), the tags row (`.jn-props` with `.jn-tag`s), `<Alert>`s for `_actionError`/`_saveError`, then `<MarkdownPreview Markdown="@_note.Body" ImagesNoteId=… />` **only in Reading**, which removes the per-keystroke render cost while editing. Keep the classes `note-view` and `markdown-preview` on the reading body wrapper.
        - Source:
          - Owner: the title `<input class="jn-title-input" placeholder="Untitled note" aria-label="Title" …>` and `TagInput` with `@key="_draftVersion"`.
          - Edit recipient: read-only title and tags, plus the "only the owner can change the title or tags" help line.
        - Then `<div hidden="@(_mode != NoteMode.Source)"><TextNoteEditor @ref="_textEditor" … /></div>`.
        - **The editor stays mounted in Reading mode** (hidden, not removed) whenever `CanEditBody` or it is a draft. That keeps the textarea's native undo stack, caret and scroll position, and the paste listener stays attached.
      - **Right sidebar:** `<SectionContent SectionName="@ShellSections.RightSidebar"><div class="jn-right-panels">` with `<NoteOutlinePanel>`, `<NoteDetailsPanel>` and `<NoteSharingPanel>` (steps 35–37) `</div></SectionContent>`. It is rendered only when `_note` is loaded.
      - **Status:** `<SectionContent SectionName="@ShellSections.Status">` with `SaveStatusText` (draft: "Not saved yet"/"Saving…"; Source with an existing note: "Saving…" / "Unsaved changes" / "All changes saved"; Reading with an existing note: "Reading" unless a save is pending or in flight, in which case the same save text is shown). Then `@NoteText.CountWords(_note.Body) words`. Cache the count per `Body` reference so it's computed once per change. The exact strings matter: `Ui.WaitForAutosaveAsync` waits for them, and they must appear **only** here.
      - **Dialogs:** `<ConfirmDialog @ref="_confirm" />` outside every `@if`, and the share `<Dialog>` inside `@if (_access?.IsOwner == true)` (the existing gating comment stays).
    - **Strings:**
      - Trash confirm: title `Move "@name" to Trash?`, message "You can restore it from Trash until you delete it there.", confirm `Move to Trash`.
      - Leave: unchanged. Draft discard: unchanged.
    - **Tree refresh:** `[CascadingParameter] NoteTreeRefresher? TreeRefresher`. Call `await (TreeRefresher?.RequestAsync() ?? Task.CompletedTask)`:
      - after `SaveNewAsync` succeeds (before navigating);
      - after a successful `Metadata`-scope save in `SaveNowAsync` **when the owner's title or tags changed** (compare against the values last saved; never after `ContentOnly`);
      - after Trash, Leave, and every share mutation.
      - The call is fire-and-forget safe: the layout swallows its own errors.
34. **`src/JNotes.Client/Notes/TextNoteEditor.razor`.**
    - Delete `_showPreview`, the Hide/Show button, the split grid and the embedded `MarkdownPreview`.
    - Render the `<Alert>`, then `<MarkdownToolbar>` (the mockup's `.toolbar` style above the textarea), then the `<textarea class="note-editor-textarea jn-source" aria-label="Note body">`.
    - Add `public ValueTask RevealLineAsync(int line)`, which calls a new export `revealLine(textarea, line)` in `markdown-toolbar.js`: compute the line's start offset, `setSelectionRange`, focus, and scroll the caret into view (set `scrollTop` from line-height × line for an internally scrolling textarea, then `scrollIntoView({block:'center'})` on the textarea's container for page scroll; approximate with wrapped lines; manual check).
    - `note-editor.css`: remove the split, the `.note-editor-preview` rules and `--note-editor-height` use. The textarea gets `width:100%; min-height:60vh; border:0; background:none; resize:none; font:14px/1.75 var(--font-mono)`, plus `field-sizing: content` inside `@supports (field-sizing: content)` so it grows with the text where supported.
35. **`src/JNotes.Client/Notes/NoteOutlinePanel.razor` (new; injects nothing).**
    - Parameters: `IReadOnlyList<MarkdownHeading> Headings`, `EventCallback<MarkdownHeading> OnSelect`.
    - `<section class="jn-panel"><h2>Outline</h2>` with one `<button class="jn-row jn-outline-d@(level)">` per heading. Levels 1–6 are indented by level relative to the shallowest heading. Show "No headings" when empty.
    - The page computes `Headings` with `IMarkdownRenderer.ExtractHeadings(_note.Body)`:
      - In Reading mode, recompute when `Body` changes.
      - In Source mode, recompute on a 300 ms debounce timer. Reuse an `AutosaveDebouncer` with a no-save callback, or a `CancellationTokenSource` with `Task.Delay`.
    - `OnSelect`:
      - Reading: `note-outline.js` `scrollToHeading(id)`, which finds `document.getElementById(id)` and calls `scrollIntoView({ behavior: 'smooth', block: 'start' })` (`behavior: 'auto'` under `prefers-reduced-motion`).
      - Source: `_textEditor.RevealLineAsync(heading.Line)`.
      - New module `src/JNotes.Web/wwwroot/js/note-outline.js`, imported lazily by the page.
36. **`src/JNotes.Client/Notes/NoteDetailsPanel.razor` (new).** A key/value grid (mockup `.kv`) with:
    - "Updated": `TimeZoneProvider.ToAppTimeZone(UpdatedAt).DateTime.ToString("g")`, as today.
    - "Created".
    - "Access": "You own this note", or "Shared by X · Can edit" / "Shared by X · View only".
    - Wrapper class `jn-details`. Drafts show "Not saved yet".
    - Parameters only; the page passes the formatted strings.
37. **`src/JNotes.Client/Notes/NoteSharingPanel.razor` (new; the summary only; `NoteSharePanel` remains the dialog content).**
    - Owner: up to 5 recipients (name and permission), "Not shared with anyone yet." when empty, and a `jn-btn` "Manage sharing" raising `OnManage`, which opens the dialog.
    - Recipient: "Shared by X", their permission, and a "Leave" `jn-btn jn-btn-danger` raising `OnLeave`.
38. **Delete** `src/JNotes.Client/Pages/NoteView.razor` and `src/JNotes.Client/Pages/NoteEditor.razor`. Grep for `NoteView`/`NoteEditor` in `src` and update comments, for example `NoteListView`'s reference to "NoteEditor.razor's Id route parameter".
39. **`src/JNotes.Client/Notes/MarkdownPreview.razor`.** No API change; ids come from the pipeline. Typography lives in `markdown-preview.css` (from Plan 1).
40. **UI tests (Phase E):**
    - `Infrastructure/Ui.cs`:
      - Add `MoreActionsAsync(IPage page)`, which clicks `GetByRole(AriaRole.Button, new() { Name = "More actions" })`.
      - Add `MenuItem(IPage, string name) => page.GetByRole(AriaRole.Menuitem, new() { Name = name, Exact = true })`.
    - `EditorTests.Edit_autosave_Close_persists` becomes `Edit_autosave_Read_persists`: click `GetByRole(Link, "Read")` instead of "Close", then expect `/notes/{id}$` and `.markdown-preview` contains the marker.
    - `CreateNoteTests`:
      - Before the preview assertions, click `GetByRole(AriaRole.Button, new() { Name = "Read" })` (the draft toggle) or press `Control+E`.
      - Replace `.note-editor-preview` with `.note-view .markdown-preview` in `ExpectTaskListAsync` and the mermaid wait.
      - Then click "Save".
      - `Image_button_uploads_and_renders`: assert the body value, then toggle to Read and assert `.markdown-preview img` loads.
      - `.jn-meta .jn-chip` count 0 becomes `.jn-details .jn-chip` count 0. Still meaningful: no type chip.
    - `SharingTests`:
      - Share: `Ui.MoreActionsAsync`, then `Ui.MenuItem(page, "Share")`.
      - "Shared with 1": expect the `.jn-right-panels` sharing panel to contain "bob", and use `GetByRole(Button, "Manage sharing")` to reopen.
      - Bob's checks: `.jn-meta` becomes `.jn-details` (contains "View only"); the "Edit" link count is 0, unchanged.
    - `TrashTests.TrashFromViewAsync`: `MoreActionsAsync`, then `MenuItem("Move to Trash")`, then `ConfirmDialogAsync(page, "Move to Trash")`.
    - `PdfExportTests`: `MoreActionsAsync`, then `var link = Ui.MenuItem(page, "Export PDF")`. The `href`/`target` assertions are unchanged.
    - `LegacyChecklistTests`: `.jn-meta .mud-chip` / `.jn-meta .jn-chip` becomes `.jn-details .jn-chip`. The `.note-view .markdown-preview` selector is kept by step 33.
    - `SessionLossTests`: unchanged ("Edit" is still a link; the expected `returnUrl=%2Fnotes%2F{id}%2Fedit` still holds, because the click pushes `/notes/{id}/edit` and then the 401 redirect fires). **Verify** this: after the mode switch the page makes no request, so the 401 now comes from the layout's Recent/tree refresh on `LocationChanged`. If no `/api` request fires, change the test to navigate with `GotoAsync($"/notes/{id}/edit")` and document why.
    - New `tests/JNotes.UiTests/NotePageTests.cs`:
      - `Ctrl_E_toggles_and_keeps_unsaved_typing`: in Source, type, press `Control+E` immediately (before autosave), expect the preview to contain the text, press `Control+E` again, expect the textarea value intact, then wait for autosave.
      - `Read_recipient_cannot_enter_source`: share Read with bob; bob opens `/notes/{id}/edit`, ends at `/notes/{id}`, and `Control+E` does nothing.
      - `Draft_can_preview_before_save`.
      - `Switching_notes_resets_per_note_state`: open note A in Source, go to note B through the tree, and expect B's body in the textarea; `Control+Z` there must not bring back A's text.
      - `Outline_click_scrolls_to_heading`: seed a long note with `## Target` near the end, click "Target" in the outline, and expect `#jn-h-N` in the viewport (`ToBeInViewportAsync`).
      - `Right_sidebar_toggle_and_mobile_overlays`: at 1280px toggle the right sidebar hidden and shown; at 800px open the left and the right overlays from the view header, and the scrim closes them.
      - `Every_ribbon_action_is_reachable_on_a_narrow_screen`: at 800px, open the sidebar and find New note, All notes, Shared with me, Trash, Switch theme, My account and Sign out (plus Administration for admin).
41. **Verify Phase E:**
    - `dotnet build JNotes.slnx`, format, `dotnet test JNotes.slnx`, `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests` (all classes).
    - `rg -n "NavigateTo\(" src/JNotes.Client` and review each new call: all of them target WASM routes from WASM-only pages, so no `forceLoad` is needed.

### Phase F: Docs

42. **`CLAUDE.md`** (with the user's approval):
    - **Notes UI:** rewrite "Opening a note lands on a read-only view…" for `NotePage`:
      - Three routes, one instance, mode from the URL plus `LocationChanged`, no reload on a mode change.
      - The draft toggle is in place; the editor stays mounted while hidden.
      - Ctrl/Cmd+E is in `editor-lifecycle.js`.
      - The Read-recipient rules.
      - The more menu and its strings.
      - The status-bar save texts (the UI tests depend on them).
      - Replace every `NoteView`/`NoteEditor`/`.note-editor-preview` reference.
    - **Sidebar section:** tag tree (`TagTree.Build` rules, case-insensitive merge, shared notes included, Untagged, counts, refresh triggers and the 60 s staleness bound, `NoteTreeRefresher` cascading value, Recent kept separate), Collapse all, and the `SectionOutlet` names (`ShellSections`) with the `.jn-right-panels` `:has` rule.
    - **Theme:** `ThemePreference` in `UserSettings` under key `ThemePreference`; `PUT /api/account/theme`; `App.razor` reads it per full load (claims user id, failure falls back to System, skipped for `/Error`); `theme.js` in head with no flash; `mermaid-preview.js` follows `data-theme`; the PDF is still light; anonymous pages follow the OS.
    - **Markdown:** `HeadingIdMarkdownExtension` is UI-only (`jn-h-{n}`, never in `CreateBaseBuilder`, so the PDF is unaffected); `ExtractHeadings`.
    - **HTTP API endpoint list:** add `PUT /api/account/theme`.
    - **Tests section:** `ThemeTests`, `TagTreeTests`, `NotePageTests`; the "Does not cover" list gains the outline caret approximation in Source mode.
43. **`README.md`:** the features list gains tag tree, Source/Reading and light/dark/system themes. Line 77 says "Obsidian-style interface with dark and light themes".
44. **`docs/README.md` index and a short user doc:** add a "Using JNotes" section to an existing page (recommend `docs/README.md`) covering nested tags with `a/b`, Ctrl/Cmd+E and the theme choice. `docs/pdf-export.md`: "even though the app itself is dark" becomes "whatever theme you use".

## Tests to add or update
- **Unit (`tests/JNotes.Tests`):** `Notes/TagTreeTests.cs`, `Notes/NoteTextTests.cs`; additions to `Serialization/MarkdownRendererTests.cs` (ids, `ExtractHeadings`, escaping) and `Serialization/PdfMarkdownRendererTests.cs` (no ids); `Contracts/JsonContractTests.cs` (`SetThemeRequest`, `MyAccount.Theme`); `Integration/AccountServiceTests.cs` (theme per user, unknown value reads as System); `TestDoubles/StubSettingsService.cs` (compile).
- **API (`tests/JNotes.ApiTests`):** `AccountApiTests` (theme GET/PUT, validation, isolation), `ApiAuthTests` expected-route list, `ClientContractTests` (`SetMyThemeAsync`). The route enumeration's auth, antiforgery and forbidden-segment tests cover the new route automatically.
- **UI (`tests/JNotes.UiTests`):** new `ThemeTests`, `TagTreeTests` and `NotePageTests`; updates to `EditorTests`, `CreateNoteTests`, `SharingTests`, `TrashTests`, `PdfExportTests` and `LegacyChecklistTests`, a verification of `SessionLossTests`, and the new `Ui.MoreActionsAsync`/`Ui.MenuItem` helpers. Theme tests use throwaway users so the shared `admin`/`bob` keep System.

## Manual verification (for the tester)
Use the throwaway instance from Plan 1's manual section (database `jnotes_manual_ui`, `NOTES_PATH=/tmp/jnotes-manual/notes`, admin `admin`/`Test1234`), with `jnotes-debug-pdf` running for PDF.

1. With the OS in light mode, open `/login`: light, with no dark flash. Switch the OS to dark: the login page follows live.
2. Sign in. The app follows the OS. Click the ribbon theme button: it flips instantly, mermaid diagrams re-render in the matching theme, and a hard reload shows no flash. `/account` shows the matching radio. Choose "Match system", then change the OS: the app follows.
3. Open `/settings` (circuit): the theme button works there too, the console is clean, and the server log has no errors. Export a PDF: still light.
4. Create notes tagged `home/renovation`, `Home/garden` and `reading`, plus one untagged note. The tree shows `home` (one folder, count 2) with `renovation` and `garden` inside, `reading`, and Untagged (1). "Collapse all" works. A note with two tags appears under both.
5. Open a note: the breadcrumb is "home / renovation / Title". Ctrl/Cmd+E switches to Source; type; Ctrl/Cmd+E back shows the text in the preview. The status bar moves from "Unsaved changes" to "All changes saved", and the word count updates. Undo (Cmd+Z) in Source still works after toggling.
6. Outline: in Reading, clicking a heading scrolls to it. In Source, clicking puts the caret on that heading line (approximate on long wrapped lines).
7. More menu: Share opens the dialog (keyboard: Esc closes it and focus returns to the menu button); Export PDF opens a new tab; Move to Trash confirms and lands on `/`; the tree no longer shows the note.
8. As a second user (Member) given Read: no edit toggle, Ctrl/Cmd+E does nothing, `/notes/{id}/edit` lands on `/notes/{id}`, the right sidebar says "Shared by admin · View only", and the more menu has Export PDF and Leave.
9. At 800px wide: the ribbon is hidden. From the view header, open the left sidebar (tree, plus account section with My account, Administration, Switch theme, Sign out) and the right sidebar (outline, details, sharing). The scrim and Esc close both. Touch targets are at least 40px.
10. Accessibility spot check: keyboard-only through the tree (Tab, Enter expands), the more menu (arrows) and dialogs. A screen reader announces folder expanded or collapsed state.
11. Clean up as in Plan 1.

## Risks and edge cases
- **Mode switch must not reload.** A regression that reloads on `/notes/{id}` ↔ `/edit` silently drops typing that is still in a debounce. The guard in `OnParametersSetAsync`, plus `NotePageTests.Ctrl_E_toggles_and_keeps_unsaved_typing`, covers it.
- **`LocationChanged` vs `SwapNoteAsync`.** A navigation to a *different* note id still goes through `OnParametersSetAsync` (the `Guid` changed). The `LocationChanged` handler must only set `_mode`, never load.
- **The hidden textarea still receives paste** only when focused; it can't be focused while hidden, so this is harmless. `editor-lifecycle.js`'s `visibilitychange` flush applies in both modes.
- **Ctrl+E inside other inputs** (search box, tag input) also toggles. This is acceptable and Obsidian-like. Ctrl+Shift+E and Alt combinations are left alone.
- **Tree cost on large collections:** one unbounded `GET /api/notes` at start, after structural edits, and at most once a minute on navigation. With thousands of notes this is hundreds of KB. If it hurts, a later follow-up adds a lean `GET /api/notes/tree` (id, title, tags, shared flag) or compression for `/api`. This is a documented decision, not part of this plan.
- **Stale tree:** another user's share or rename appears within 60 s of the next navigation, or on reload. This matches the "no push" philosophy of Recent.
- **Shared notes' tags in a recipient's tree** expose the owner's tag names to the recipient. They are already visible on the note and in the list today, so there is no new exposure.
- **Case merge:** "Work" and "work" show as one folder, but the exact-tag search filter (`NoteSearchQuery.Tag`) stays case-sensitive. The tree never uses that filter (it is built client-side), so there is no inconsistency in the UI.
- **App.razor DB read per full page load:** one indexed `UserSettings` lookup. Failures fall back to System and log a Warning. It is skipped for `/Error`.
- **Stale `'Theme'` rows** from the removed toggle are ignored, because a new key is used.
- **The right sidebar `:has()` rule** needs Firefox 121+ (Safari 15.4+, Chromium 105+). `boot.css` already relies on `:has()`.
- **SectionContent ownership:** handlers in the right sidebar, header and status belong to the page, so they work and are disposed with it. In `/settings`, no section content exists and the outlets render nothing.
- **Outline caret placement in Source mode** is approximate with soft-wrapped lines (manual check only).

## Open questions
**Resolved 2026-12-05: the user approved every recommended default below, including editing `CLAUDE.md` in the docs phase.**

- **Shared-with-me notes in the tag tree.** Recommended default: include them under the owner's tags with a "shared" icon. They are already in All notes, and the tree is a view of the same list.
- **Breadcrumb segments as links.** There is no tag-filtered list page today, and `NoteSearchQuery.Tag` is exact-match only. Recommended default: plain text now; a "reveal in tree" click is a later follow-up.
- **Persist sidebar open/closed and tree expansion across reloads.** Recommended default: no (in-memory per page load). `localStorage` can be added later without server changes.
- **Edit CLAUDE.md (Phase F)?** Recommended default: yes, with the user's explicit approval.

## Out of scope
- Tabs, quick switcher / command palette, wikilinks and backlinks, graph, real folders or any storage layout change, a tag-filter list page, and a lean tree endpoint.
- Live Preview or split preview.
- `src/JNotes.Core/Export/**` (the PDF stays light, Roboto, unchanged), `PdfMarkdownRenderer`, `MarkdownRenderer.CreateBaseBuilder()`, `DisableHtml`, the mermaid fence renderer, and `wwwroot/lib/**`.
- EF model and migrations (none needed). Admin, settings or user-management endpoints (`/api` stays without them).
- The `jnotes-debug-*` containers, the user's `jnotes` database and `App_Data`, and historical `docs/plans/*.md`.
