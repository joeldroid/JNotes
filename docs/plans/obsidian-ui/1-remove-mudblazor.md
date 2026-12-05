# Plan: Remove MudBlazor and rebuild every UI piece on our own tokens and components

## Goal
MudBlazor (NuGet, CSS, JS, services) is removed from the app. Every screen keeps today's structure and behaviour. They are rebuilt with native elements (`<dialog>`, `popover`, `<select>`, `<input type="checkbox" role="switch">`) and a small set of our own Razor components, styled once with the new design tokens from `docs/plans/obsidian-ui/design.md` / `mockup.html`. The app bar is replaced by the final ribbon, so Plan 2 (`2-obsidian-shell.md`) only adds to the shell and restyles nothing.

The app is shippable after this plan. It is still dark-only, but the light token set already exists for Plan 2.

## Context found
- **Every MudBlazor usage.** 229 `<Mud…>` tags in 22 Razor files:
  - `src/JNotes.Client/Layout/{MainLayout,NavMenu,AccountMenu,RecentNotes}.razor`
  - `src/JNotes.Client/Notes/{MarkdownToolbar,NoteGroupList,NoteListItem,NoteListView,NoteSharePanel,TagInput,TextNoteEditor}.razor`
  - `src/JNotes.Client/Pages/{AccessDenied,Account,ChangePassword,NotFound,NoteEditor,NoteView,SharedWithMe,Trash}.razor`
  - `src/JNotes.Web/Components/Layout/AuthLayout.razor`
  - `src/JNotes.Web/Components/Pages/{Error,Settings}.razor`
- **MudBlazor plumbing outside the components:**
  - `IDialogService.ShowMessageBoxAsync` in `NoteEditor.razor` (inside the `NavigationLock` handler `ConfirmLeaveAsync`, and in `TrashAsync`), `NoteView.razor` (`LeaveAsync`, `TrashAsync`) and `Trash.razor` (`PurgeAsync`).
  - `IBrowserViewportService` is used only in `MainLayout.razor` (it closes the drawer on navigation below md).
  - `Icons.Material.*` is used in 10 files, including `ChangePassword.razor`'s `_newPasswordAdornmentIcon`.
  - Utility classes: `d-md-none`/`d-none d-md-flex` (`AccountMenu`), `mt-2` (`NoteEditor`), `mb-1` (`Settings`), `pa-4` (`src/JNotes.Client/Routes.razor` line 15).
  - Login/Setup use raw `mud-paper mud-elevation-2`, `mud-typography-*` and `mud-button-*` classes.
- **Registration and packages:**
  - `AddMudServices()` is called in `src/JNotes.Client/Program.cs` (line 12, `using MudBlazor.Services`) and `src/JNotes.Web/Program.cs` (line 140, `using MudBlazor.Services` at line 29).
  - `<PackageReference Include="MudBlazor" Version="9.14.0" />` is in `src/JNotes.Client/JNotes.Client.csproj` and `src/JNotes.Web/JNotes.Web.csproj`.
  - `@using MudBlazor` is in `src/JNotes.Client/_Imports.razor` and `src/JNotes.Web/Components/_Imports.razor`. Both also have `@using JNotes.Client.Theme`.
  - `src/JNotes.Web/Components/App.razor` links `_content/MudBlazor/MudBlazor.min.css` and `_content/MudBlazor/MudBlazor.min.js`.
  - `src/JNotes.Client/Theme/JNotesTheme.cs` is the `MudTheme`.
- **CSS that depends on MudBlazor:**
  - Use `--mud-palette-*` / `--mud-default-borderradius`: `auth.css`, `autofill.css`, `boot.css`, `markdown-preview.css`, `mermaid.css`, `nav-menu.css`, `note-editor.css`, `note-list.css`, `settings.css` (all in `src/JNotes.Web/wwwroot/css/`).
  - Target `.mud-*` classes: `nav-menu.css`, `note-editor.css` (`.mud-file-upload`), `settings.css`.
  - The comments in `variables.css`, `fonts.css` and `MainLayout.razor.css` mention MudBlazor.
- **The "interactive" marker:**
  - `boot.css` uses `body:has(.mud-layout) .jn-boot { display:none }`.
  - `tests/JNotes.UiTests/Infrastructure/UiSession.cs` `GotoInteractiveAsync` waits on `.mud-layout`.
  - `tests/JNotes.UiTests/BootFailureTests.cs` asserts `.mud-layout` count 0, then waits for it.
  - `boot-failure.js` only rewrites `.jn-boot` and does not reference `.mud-layout`.
- **UI-test selectors that must change:**
  - `.mud-popover-open`: `AccountTests` lines 99 and 106, `RenderModeBoundaryTests` line 37, `SharingTests` line 70.
  - `.mud-dialog`: `Ui.ConfirmDialogAsync`, `SharingTests` line 23.
  - `.mud-chip`: `CreateNoteTests`, `DraftGuardTests`, `LegacyChecklistTests`, `TrashTests`.
  - `.mud-nav-link svg`: `CreateNoteTests` line 66.
  - `.mud-menu` / `.mud-button-icon-end`: `NewNoteButtonTests` line 23.
  - `.mud-drawer` / `mud-drawer--closed`: `ResponsiveTests`.
  - `/_content/MudBlazor/MudBlazor.min.css`: `SmokeTests` line 18.
  - `.jn-account-toggle-appbar`: `AccountTests`, `RenderModeBoundaryTests`.
  - Raw `GetByRole(Link, "New Note")`: `AccountTests.SignInAsync`, `SessionLossTests.StartSignedInAsync`.
- **Tests that select by accessible name** (Playwright role/label queries are case-insensitive substring matches unless `Exact = true`):
  - Labels: "Note body", "Title", "First name", "Email", "Current password" / "New password" / "Confirm new password" (`Exact`).
  - Placeholders: "Untitled note", "Add a tag…", "Search people…", "Search" (`Exact`, in `SearchTests` and `SessionLossTests`).
  - Comboboxes: "Permission for the new person" and "Permission for bob" in `SharingTests`.
  - Option text: "Add new tag “x”" and "bob (bob)".
  - CSS classes the tests use and that must survive: `.jn-note-item`, `a.jn-note-link`, `.jn-share-chip`, `.jn-share-row`, `.jn-trash-item`, `.jn-tag-input`, `.jn-meta`, `.note-view`, `.markdown-preview`, `.note-editor-preview`, `.jn-nav-recent-list`, `.jn-nav-new`.
- **Dual-mode rule (CLAUDE.md "Render-mode split").**
  - `Routes`, `MainLayout`, `NavMenu`, `AccountMenu`, `RecentNotes` and `RedirectToLogin` run in WASM and in the `/settings` circuit. They may inject only `INoteService`, `IAccountService`, `AuthenticationStateProvider`, `NavigationManager`, `ILogger<>` and `RouteAssemblies` (`IBrowserViewportService` goes away here).
  - Any JS interop in a component that also renders in the circuit keeps a `JSDisconnectedException` guard. `BL0016` is off for Client (see the `JNotes.Client.csproj` comment, which names `MainLayout` as the guarded one).
  - Cross-mode links are plain `href`s. A programmatic `NavigateTo` across modes needs `forceLoad: RendererInfo.Name != "WebAssembly"`; only `NavMenu`'s search does this today.
- **Security rules that must survive:**
  - Settings' user dialogs stay inside `<AuthorizeView Roles="Admin">`, because event dispatch is scoped to the render tree.
  - The `@key` "rebuild after a refused change" trick stays (`_securityVersion` in `Settings.razor`, `Version` in `NoteSharePanel`). Native `<select>` and checkbox keep their DOM state just like Mud inputs did.
  - Sign-out stays a plain `<form method="post" action="/logout">`.
  - `/login` and `/setup` stay static SSR with plain forms.
- **Fonts.** `fonts.css` declares vendored Roboto for the UI. PDF export reads the same `.woff2` files through `PdfExportAssets.Fonts` (`src/JNotes.Core/Export/IPdfExportAssetSource.cs` lines 20–22), so the files under `wwwroot/lib/roboto/` must stay and only `fonts.css` goes. `src/JNotes.Core/Export/note-pdf.css` has its own `@font-face` rules.
- **Accessibility features MudBlazor gave for free, and their replacements:**
  - Dialog focus trap and Esc: replaced by native `showModal()`, which makes the page inert, closes on Esc through the `cancel` event, and restores focus to the previously focused element on close. Backdrop-click close and the close callback are added in JS.
  - Menu: replaced by the native `popover`, which gives light dismiss, Esc and top layer. Arrow keys and item-click close are added in JS.
  - Autocomplete: replaced by the ARIA 1.2 combobox pattern, with `aria-activedescendant` keeping focus in the input.
  - Select: replaced by native `<select>`.
- **Project rules that apply:**
  - Plain hand-authored CSS under `wwwroot/css/`, one `@import` per concern in `app.css`, native nesting, no build step.
  - `EnforceCodeStyleInBuild` is on: run `dotnet format --verify-no-changes`.
  - Debug containers are never touched (`jnotes-debug-db` on 5432).
  - No bUnit, so Razor behaviour is covered by the Playwright suite plus manual checks.

## Steps

### Phase A: Foundation (new tokens, CSS and components; nothing uses them yet; builds)

1. **`src/JNotes.Web/wwwroot/css/tokens.css` (new).**
   - Port the mockup's token block verbatim in spirit:
     - `:root`: `--font-ui`, `--font-mono`, `--ribbon-w: 44px`, `--left-w: 264px`, `--right-w: 260px`, `--header-h: 40px`, `--status-h: 24px`, `--measure: 700px`, `--r-s: 4px`, `--r-m: 8px`.
     - `[data-theme="dark"]` and `[data-theme="light"]` blocks with `color-scheme`, `--bg`, `--bg-side`, `--bg-raised`, `--bg-input`, `--hover`, `--active`, `--border`, `--border-strong`, `--text`, `--muted`, `--faint`, `--danger`, `--shadow`.
   - Add semantic status colours that MudBlazor used to supply (`--warning`, `--success`, `--info`) per theme. They must meet AA as text on `--bg`.
   - **Accent as one block.** Define `--accent`, `--on-accent` and `--link` per theme with no `data-accent` attribute. Put a comment listing the three candidate values (violet / rose / teal from the mockup), so the reviewer's accent choice is a three-line edit.
   - **Contrast** (verify each pair with a contrast checker and record the ratios in a comment): the mockup already
     carries the corrected values, violet `--accent: #6d55d9` (5.3:1 with white; the first draft's lighter violet
     failed AA for 13px button text) and `--faint: #949494` dark / `#6b6b6b` light (above 4.5:1 on `--bg-side`).
   - The light set is unused until Plan 2. `App.razor` keeps `data-theme="dark"`.
2. **`src/JNotes.Web/wwwroot/css/controls.css` (new).**
   - Class-scoped styles only, no element selectors yet, so MudBlazor screens are untouched while both exist.
   - Classes (ported from the mockup's `.btn`, `.icon`, `.field`, `.switch`, `.tag`, `.menu`, `dialog`, `.row`):
     - `.jn-btn`, `.jn-btn-primary`, `.jn-btn-danger`, `.jn-btn-quiet`
     - `.jn-icon-btn` (30×30), `.jn-avatar`
     - `.jn-field` (text, password, number and `<select>`), `.jn-field-label`, `.jn-help`, `.jn-switch`
     - `.jn-tag`, `.jn-tag-remove`, `.jn-chip`
     - `.jn-alert`, `.jn-alert-error`, `.jn-alert-warning`, `.jn-alert-success`, `.jn-alert-info`
     - `.jn-table`, `.jn-dialog` (plus `::backdrop`), `.jn-menu`, `.jn-menu-header`, `.jn-menu-item`, `.jn-menu-sep`
     - `.jn-combobox`, `.jn-combobox-list`, `.jn-combobox-option[aria-selected=true]`
     - `.jn-loading`, `.jn-muted`, `.jn-page-title`, `.jn-setrow`
   - Sentence case: no `text-transform`.
   - `:focus-visible` outline `2px solid var(--link)` on these classes.
   - `.jn-dialog { overflow: visible }`, so a combobox list inside a dialog isn't clipped; scrollable regions inside dialogs get their own `max-height` and `overflow: auto`.
   - At `@media (max-width: 900px)`: `.jn-icon-btn` and `.jn-menu-item` get a 40px minimum size.
   - At `@media (prefers-reduced-motion: reduce)`: no transitions.
3. **`src/JNotes.Web/wwwroot/css/app.css`.** Add `@import url("tokens.css");` (after `variables.css`) and `@import url("controls.css");`.
4. **Icons.**
   - Create `src/JNotes.Client/Components/IconName.cs`, an enum with: `PanelLeft`, `PanelRight`, `SquarePen` (new note), `Files`, `Users`, `Trash`, `Settings`, `Search`, `ChevronRight`, `ChevronDown`, `ChevronsDownUp`, `Pencil`, `BookOpen`, `Ellipsis`, `Image`, `X`, `Plus`, `LogOut`, `User`, `Eye`, `EyeOff`, `Save`, `FileText`, `Share`, `FileDown`, `Moon`, `Sun`, `Bold`, `Italic`, `List`, `ListOrdered`, `Table`, `Workflow`, `UserPlus`, `DoorOpen`.
   - Create `src/JNotes.Client/Components/IconPaths.cs`, `internal static`, a `switch` from `IconName` to the SVG inner markup (`<path …/>` strings).
   - Copy the markup from **Lucide** (ISC) at one pinned version, for example from the `lucide-static` package's `icons/*.svg`. Use the inner elements only.
   - Add `src/JNotes.Client/Components/LUCIDE-LICENSE.txt` with the ISC text and the version.
   - Create `src/JNotes.Client/Components/SvgIcon.razor`. Parameter `IconName Name`, optional `Class`. It renders `<svg class="jn-svg @Class" viewBox="0 0 24 24" aria-hidden="true" focusable="false">@((MarkupString)IconPaths.For(Name))</svg>`. The markup is trusted compile-time constants, never user input.
   - CSS (in `controls.css`): `.jn-svg { width:16px; height:16px; fill:none; stroke:currentColor; stroke-width:1.75; stroke-linecap:round; stroke-linejoin:round; flex:none }`.
   - Do **not** name the type `Icon` or `Icons` (avoid `MudBlazor.Icons` ambiguity while both exist).
5. **`src/JNotes.Web/wwwroot/js/ui.js` (new classic script, no module).** It defines `window.jnotesUi` and uses delegated listeners only: no `innerHTML`, no per-instance attach.
   - **Dialogs:**
     - `jnotesUi.showDialog(el, dotnetRef)`: set `el.returnValue = ''`, call `el.showModal()`. The first time per element, add a `close` listener that calls `dotnetRef.invokeMethodAsync('OnNativeClose', el.returnValue)`. Store the ref in a `WeakMap`.
     - `jnotesUi.closeDialog(el)`: calls `el.close()` if open.
     - `jnotesUi.detachDialog(el)`: removes the listener and the stored ref, then closes the dialog. This must run before the .NET ref is disposed, otherwise a late `close` calls a disposed reference and logs a console error, which fails UI tests.
     - Delegated `click` on `dialog.jn-dialog`: when `event.target === dialog` (a backdrop click), call `close()`, matching MudBlazor's default backdrop close.
   - **Menus** (`[popover].jn-menu`):
     - Capture-phase `toggle` listener on `document`. On `newState === 'open'`, position the popover with `position: fixed` from its invoker's `getBoundingClientRect()`. The invoker is found as `[popovertarget="<id>"]`.
     - `data-placement="right-end"` (ribbon: to the right, bottom-aligned) or `"bottom-end"` (default), flipped to stay inside the viewport.
     - Then focus the first `[role=menuitem]`.
     - `keydown` inside a `.jn-menu`: ArrowDown/ArrowUp/Home/End move focus among `[role=menuitem]:not([disabled])`; Tab calls `hidePopover()`.
     - Delegated `click` on `.jn-menu [role=menuitem]` calls `hidePopover()` on the containing popover. Without this, a link item navigates client-side and the menu stays open, because the layout DOM survives.
   - **Comboboxes:**
     - Delegated `keydown` on `input.jn-combobox-input`: when `aria-expanded="true"`, `preventDefault()` for ArrowDown, ArrowUp, Enter and Escape.
     - Also `preventDefault()` for Tab when `aria-activedescendant` is non-empty, so Tab selects instead of moving focus.
     - The C# side still receives the keydown and does the work. Blazor can't decide `preventDefault` per key at event time, which is why this lives in JS.
   - Load it from `App.razor` for both interactive modes (step 6).
6. **`src/JNotes.Web/Components/App.razor`.** Inside `@if (RenderModeForPage is not null)`, add `<script src="@Assets["js/ui.js"]"></script>` before `blazor.web.js`. Leave the MudBlazor links for now.
7. **`src/JNotes.Client/Components/Dialog.razor` (new; dual-mode safe; replaces `MudDialog`).**
   - Parameters:
     - `bool Open`, `EventCallback<bool> OpenChanged`
     - `string? Title`, `RenderFragment? TitleContent`, `RenderFragment ChildContent`, `RenderFragment? Actions`
     - `string? Class`, `string Width = "min(32rem, 92vw)"`
   - Renders `<dialog @ref class="jn-dialog @Class" aria-labelledby="@_titleId">` with `<h2 id="@_titleId">`, the body and a `<div class="jn-dialog-actions">`.
   - `OnAfterRenderAsync`: if `Open != _shown`, call `jnotesUi.showDialog` / `jnotesUi.closeDialog` through `IJSRuntime` and set `_shown`.
   - `[JSInvokable] OnNativeClose(string returnValue)`: set `_shown = false`. If `Open`, invoke `OpenChanged(false)`. Also raise a public `event Action<string>? Closed` for `ConfirmDialog`.
   - Wrap all interop in `try { … } catch (JSDisconnectedException) { }`, because Settings uses this inside the circuit.
   - Implement `IAsyncDisposable`: `detachDialog`, then dispose the `DotNetObjectReference`.
8. **`src/JNotes.Client/Components/ConfirmDialog.razor` (new; replaces `ShowMessageBoxAsync`).**
   - Wraps `Dialog`. Public `Task<bool> ConfirmAsync(string title, string message, string confirmText, string cancelText = "Cancel", bool danger = true)` backed by a `TaskCompletionSource<bool>`.
   - Buttons: Cancel (`jn-btn`, `autofocus` so a stray Enter doesn't confirm a destructive action) and confirm (`jn-btn-danger` or `jn-btn-primary`). Each completes the TCS and closes.
   - Esc and backdrop clicks complete it with `false`, through `OnNativeClose`.
   - A second `ConfirmAsync` while one is pending completes the old one with `false`.
   - Pages hold it with `@ref`. It is page-local, **not** a layout-level service: a WASM-only service injected in the layout would break `/settings`.
9. **`src/JNotes.Client/Components/PopoverMenu.razor` (new; replaces `MudMenu`).**
   - Parameters: `RenderFragment TriggerContent`, `string TriggerClass`, `string AriaLabel`, `string? TriggerTitle`, `string Placement = "bottom-end"`, `string? MenuClass`, `RenderFragment ChildContent`.
   - Renders `<button type="button" class=@TriggerClass popovertarget=@_id aria-haspopup="menu" aria-label=@AriaLabel title=@TriggerTitle>` plus `<div id=@_id popover class="jn-menu @MenuClass" role="menu" data-placement=@Placement>`.
   - No interop and no state, so it works in both modes. Items are `<a role="menuitem" class="jn-menu-item">` and `<button role="menuitem">`.
   - Generate `_id` once per instance (`"jn-menu-" + Guid.NewGuid().ToString("N")`).
10. **`src/JNotes.Client/Components/Combobox.razor` (new, generic `TItem`; replaces `MudAutocomplete`).**
    - Parameters:
      - `Func<string, CancellationToken, Task<IReadOnlyList<TItem>>> Search`
      - `Func<TItem, string> ItemText`, `RenderFragment<TItem>? ItemTemplate`
      - `EventCallback<TItem> OnSelected`, `EventCallback<string> OnEnterWithoutSelection`
      - `string? Placeholder`, `string AriaLabel`, `bool Disabled`, `int DebounceMs = 250`, `int MaxItems = 11`
    - Markup: `<div class="jn-combobox">` containing
      - `<input class="jn-field jn-combobox-input" role="combobox" aria-autocomplete="list" aria-expanded aria-controls=@_listId aria-activedescendant placeholder aria-label @bind="_text" @bind:event="oninput" @bind:after="QueueSearch" @onfocus="QueueSearch" @onkeydown="OnKeyDown" @onfocusout="Close">`
      - `<ul id=@_listId role="listbox" class="jn-combobox-list">` with `<li id="@_listId-@i" role="option" aria-selected @onmousedown:preventDefault @onclick="() => SelectAsync(item)">` items.
    - Debounce with a `CancellationTokenSource` and `Task.Delay(DebounceMs, token)`. Swallow `OperationCanceledException`. The `Search` delegates passed by pages already swallow 401s.
    - Keys (in C#):
      - ArrowDown/ArrowUp move the active index (it wraps).
      - Enter selects the active item; with no active item it invokes `OnEnterWithoutSelection(_text)`.
      - Tab selects the active item when there is one.
      - Escape closes.
    - Public `ClearAsync()` empties the text and closes. Public `FocusAsync()` calls `ElementReference.FocusAsync()`.
    - Opens on focus with an empty query (MudBlazor's `MinCharacters=0` behaviour).
11. **`src/JNotes.Client/Components/Alert.razor` (new).**
    - Parameters: `AlertSeverity Severity` (enum in the same folder: Error, Warning, Success, Info), `ChildContent`, `EventCallback? OnClose`.
    - Renders `<div class="jn-alert jn-alert-…" role="@(Severity is Error or Warning ? "alert" : "status")">` with an optional close `jn-icon-btn` (`aria-label="Dismiss"`).
12. **`src/JNotes.Client/_Imports.razor`** and **`src/JNotes.Web/Components/_Imports.razor`.** Add `@using JNotes.Client.Components`.
13. **Verify Phase A.** Run `dotnet build JNotes.slnx`, then `dotnet format JNotes.slnx --verify-no-changes`. Nothing visible changes.

### Phase B: Notes pages and components (WASM only; layout still MudBlazor; builds; UI tests for these screens pass)
For every file: remove every `<Mud…>` and `Icons.Material…`, keep every class name listed under "Context found" and keep every `@key`. Use sentence case for visible labels ("New note", "All notes", "Shared with me", "My account", "Change password", "Rescan now", "Not found").

14. **`Notes/NoteListItem.razor`.**
    - `MudPaper` becomes `<div class="jn-note-item">`. Keep `a.jn-note-link`, `.jn-note-main`, `.jn-note-title`, `.jn-note-time`.
    - Share chips become `<span class="jn-chip jn-share-chip"><SvgIcon Name="IconName.Users"/> Shared by … · Can edit</span>`, with the same text.
    - Tags become `<span class="jn-tag">@tag</span>`.
    - The time becomes `<time class="jn-note-time">`.
    - Flat rows as in the mockup's `.note`: a top border and no card.
15. **`Notes/NoteGroupList.razor`.**
    - Replace `MudExpansionPanels` with one `<section class="jn-group" @key="label">` per group. Each has an `<h2 class="jn-group-heading">` containing `<button type="button" class="jn-group-toggle" aria-expanded=… aria-controls=…>` (with a chevron `SvgIcon`, the label and `<span class="jn-group-count">(n)</span>`), then `<div id=… class="jn-note-list" hidden="@collapsed">`.
    - Keep `_collapsedGroups` and the "rendered unconditionally" comment.
    - Loading and empty states use `<p class="jn-loading">` / `<p class="jn-muted">`.
16. **`Notes/NoteListView.razor`.** `MudText`/`MudLink` become `<p class="jn-muted">Search results for “…” · <a href="/">Clear</a></p>`.
17. **`Pages/SharedWithMe.razor`, `Pages/Trash.razor`, `Pages/NotFound.razor`, `Pages/AccessDenied.razor`.**
    - Use `<h1 class="jn-page-title">` and `<p class="jn-muted">`.
    - Trash rows: `<div class="jn-trash-item">` with `.jn-tag` tags and `jn-btn` "Restore" / `jn-btn jn-btn-danger` "Delete forever".
    - Replace Trash's `IDialogService` with `<ConfirmDialog @ref="_confirm" />` and `await _confirm.ConfirmAsync($"Permanently delete \"{name}\"?", "This can't be undone.", "Delete forever")`.
    - Remove `@inject IDialogService`.
18. **`Notes/TagInput.razor`.**
    - Chips become `<span class="jn-tag">@current <button type="button" class="jn-tag-remove" aria-label="Remove tag @current" @onclick=…><SvgIcon Name="IconName.X"/></button></span>`.
    - The autocomplete becomes `<Combobox TItem="string" @ref="_combobox" @key="_inputVersion" Search="SearchAsync" ItemText="t => t" OnSelected="OnSelectedAsync" OnEnterWithoutSelection="OnSelectedAsync" Placeholder="Add a tag…" AriaLabel="Tags">`. The `ItemTemplate` keeps the exact text `Add new tag “{item}”` for `_newTagCandidate`.
    - After a selection, call `_combobox.ClearAsync()` and `FocusAsync()`, as today.
    - The caption becomes `<p class="jn-help">Enter or Tab adds a tag · × removes one</p>`.
    - `SearchAsync` keeps its signature (`string?` becomes `string`) and its 401/cancel swallow.
19. **`Notes/NoteSharePanel.razor`.**
    - Picker: `<Combobox TItem="ShareRecipientCandidate" @key="(Version, _pickerVersion)" … ItemText="CandidateText" Placeholder="Search people…" AriaLabel="Add a person" Disabled="Disabled" OnSelected="OnCandidateChanged">`.
    - Permissions use native `<select class="jn-field jn-share-permission" aria-label="Permission for the new person" @bind="_newPermission" disabled=…>` with `<option value="Read">View only</option><option value="Edit">Can edit</option>`.
    - Row selects: `value="@current.Permission" @onchange="e => OnPermissionChanged.InvokeAsync((current.UserId, Enum.Parse<NoteSharePermission>((string)e.Value!)))"`.
    - **Keep** `@key="(Version, current.UserId)"`. A native select also keeps a refused value.
    - The remove button is a `jn-icon-btn` with the existing `aria-label`/`title`.
    - The Add button is a `jn-btn` with `SvgIcon UserPlus`.
20. **`Notes/MarkdownToolbar.razor`.**
    - `MudButtonGroup` becomes `<div class="jn-toolbar-group" role="group" aria-label="Markdown formatting">` / `aria-label="Diagrams"`, with `jn-icon-btn` buttons. Keep every `title`/`aria-label` and the visible "Flow →"/"Flow ↓" text.
    - Replace `MudFileUpload` with Blazor's own `<InputFile @ref="_fileInput" class="jn-visually-hidden" accept="image/png,image/jpeg,image/gif,image/webp" OnChange="OnImageChosenAsync" disabled=@ImageBusy />` and a `<button type="button" class="jn-btn" title="Insert an image (you can also paste one into the note)" disabled=@ImageBusy @onclick="OpenPickerAsync">` (Image icon, then "Image" or "Uploading…").
    - `OpenPickerAsync` calls `_fileInput.Element!.Value` through `jnotesUi`-free interop: `await JSRuntime.InvokeVoidAsync("HTMLElement.prototype.click.call", _fileInput.Element)`. An `<label for>` wrapping the input also works; pick one and verify a second pick of the same file still raises `OnChange`.
    - To allow re-picking the same file, reset the input after each upload by bumping an `@key` on the `InputFile`. This replaces `MudFileUpload.ClearAsync()`.
    - `CreateNoteTests.Image_button_uploads_and_renders` uses `input[type=file]`, which still exists.
    - Add `.jn-visually-hidden` to `controls.css`.
21. **`Notes/TextNoteEditor.razor`.**
    - `MudAlert` becomes `<Alert Severity="AlertSeverity.Error" OnClose="() => _imageError = null">`.
    - The preview toggle `MudButton` becomes `jn-btn` (still "Hide preview"/"Show preview"; Plan 2 removes it).
    - `MudPaper` becomes `<div class="note-editor-preview jn-pane">`. Keep the class.
    - Restyle `note-editor.css` to tokens: `--border-strong`, `--bg-input`, `--text`, focus `--link`, `--font-mono`. Remove the `.mud-file-upload` rules.
22. **`Pages/NoteEditor.razor`.**
    - Title: `<input class="jn-field jn-title-input" placeholder="Untitled note" aria-label="Title" @bind="_note.Title" @bind:event="oninput" @bind:after="OnMetadataEdited" aria-invalid=@(_titleError is not null) aria-describedby=…>` plus `<p id=… class="jn-field-error">@_titleError</p>`.
    - The recipient title is `<h1>`; recipient tags use `.jn-tag`.
    - `MudStack`s become flex `div`s. Keep `.jn-title-block`, `.jn-editor-fields`, `.jn-editor-actions`.
    - Buttons: Save (`jn-btn jn-btn-primary`), Discard (`<a class="jn-btn jn-btn-danger" href="/">`), Close (`<a class="jn-btn" href=…>`), Delete (`jn-btn jn-btn-danger`). Keep the names.
    - Status text: `<p class="jn-muted jn-save-status">`.
    - Replace `IDialogService` with `<ConfirmDialog @ref="_confirm" />`, rendered **outside** the `@if (_note …)` chain so it exists whenever `ConfirmLeaveAsync` runs:
      - `ConfirmLeaveAsync`: `await _confirm!.ConfirmAsync("Discard this new note?", "It hasn't been saved.", "Discard", "Keep editing")`.
      - `TrashAsync`: `ConfirmAsync($"Delete \"{name}\"?", "It will be moved to Trash, where you can restore it.", "Delete")`.
    - Behaviour (autosave, `NavigationLock`, `SwapNoteAsync`, `_accessLost`) is **unchanged**.
23. **`Pages/NoteView.razor`.**
    - Same treatment. The share dialog becomes `<Dialog Open="_shareOpen" OpenChanged="OnShareVisibleChanged" TitleContent=…>`, still **inside `@if (_access.IsOwner)`**, with a `jn-btn` "Done" in `Actions`.
    - Alerts use `<Alert>`. The meta chip becomes `<span class="jn-chip">` inside `.jn-meta`.
    - Buttons: Edit (`<a class="jn-btn">`), Share / "Shared with N" (`jn-btn`), Export PDF (`<a class="jn-btn" href target="_blank" rel="noopener">`), Delete / Leave (`jn-btn jn-btn-danger`).
    - Confirms go through `<ConfirmDialog>` with today's strings.
    - Remove the `DialogOptions` field.
24. **`Pages/Account.razor`, `Pages/ChangePassword.razor`.**
    - Use setting-row markup (`.jn-setrow`, label and help left, control right) and `<label for>` plus `<input class="jn-field">` pairs with the exact label texts ("First name", "Last name", "Email", "Current password", "New password", "Confirm new password").
    - Email: `disabled=@(!_canEditEmail)` with `<p class="jn-help">Only an admin can change your email.</p>`.
    - ChangePassword keeps `EditForm` plus `DataAnnotationsValidator` with `<InputText type=…>`. The show/hide toggle is a `jn-icon-btn` (`aria-label` "Show password"/"Hide password", `SvgIcon Eye`/`EyeOff`) next to "New password". `_newPasswordInputType` becomes a `string` ("text"/"password").
    - Headings: "My account" and "Change password".
25. **CSS for Phase B.** Rewrite `note-list.css`, `note-view.css`, `note-share.css` and `settings.css` (the `.jn-setrow` part used by Account) to tokens, with no `--mud-*` left in them.
26. **UI tests for Phase B** (`tests/JNotes.UiTests`).
    - `Infrastructure/Ui.cs`: `ConfirmDialogAsync` uses `page.Locator("dialog[open]")`. Update the doc comment.
    - `CreateNoteTests`:
      - `.jn-tag-input .mud-chip` becomes `.jn-tag-input .jn-tag`.
      - `.jn-meta .mud-chip` becomes `.jn-meta .jn-chip`.
      - `item.Locator(".mud-chip")` becomes `item.Locator(".jn-tag")`, count 1 and text = tag.
      - Leave the Recent icon selector for Phase D.
    - `DraftGuardTests`: `.mud-chip` becomes `.jn-tag`.
    - `LegacyChecklistTests`, `TrashTests`: `.mud-chip` becomes `.jn-chip` / `.jn-tag` (both assert count 0; check both selectors).
    - `SharingTests`:
      - `dialog = admin.Page.Locator("dialog[open]")`.
      - `PopoverOption` becomes `page.GetByRole(AriaRole.Option, new() { Name = text, Exact = true })`.
      - `ChoosePermissionAsync` becomes `select.SelectOptionAsync(new SelectOptionValue { Label = option })`.
      - The "View only" assertion on the select becomes `ToHaveValueAsync("Read")`.
27. **Verify Phase B.**
    - `dotnet build JNotes.slnx`, `dotnet format JNotes.slnx --verify-no-changes`, `dotnet test tests/JNotes.ApiTests`.
    - `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests --filter "FullyQualifiedName~CreateNoteTests|FullyQualifiedName~DraftGuardTests|FullyQualifiedName~EditorTests|FullyQualifiedName~SharingTests|FullyQualifiedName~TrashTests|FullyQualifiedName~LegacyChecklistTests|FullyQualifiedName~SearchTests|FullyQualifiedName~AccountTests.Profile"` passes. `.mud-layout` still exists, so `GotoInteractiveAsync` is unchanged.

### Phase C: Web pages (Settings circuit, static SSR pages, Error; builds)
Settings must leave MudBlazor **before** Phase D removes `MudDialogProvider`/`MudPopoverProvider` from the layout.

28. **`src/JNotes.Web/Components/Pages/Settings.razor`.**
    - Use sections with `<h2>` and `.jn-setrow` rows (label and explanation left, control right), as in the mockup. Every existing section and function stays: Security, Storage, Index, Images, Auto-tagging, User management, Add user, and the three dialogs. Page title stays "Administration".
    - Switch: `<input type="checkbox" role="switch" class="jn-switch" id="password-auth" @key="_securityVersion" checked="@_passwordAuthEnabled" disabled="@(!_oidc.IsConfigured && _passwordAuthEnabled)" @onchange="e => TogglePasswordAuthAsync((bool)e.Value!)">` with `<label for="password-auth">Allow username/password login</label>`. Keep the `_securityVersion` comment.
    - Numeric field: `<input type="number" class="jn-field jn-days-field" min max step="1" @bind="_imageCleanupDays" @bind:event="oninput" aria-label="Days between image cleanups">`.
    - Table: `<table class="jn-table">` with the same columns and the same disabled logic and titles on the row buttons ("Edit profile", "Reset password", "Delete").
    - Add user: `EditForm` with `<InputText>`, `<InputSelect @bind-Value="_newUser.Role">` and `<ValidationMessage For="() => _newUser.Username" />`. The last one replaces `MudTextField For=`.
    - Dialogs: `<Dialog Open="@(_editProfileTarget is not null)" OpenChanged="OnEditProfileVisibleChanged" …>` and the other two, **inside** the Administration `AuthorizeView` as today. Use `<label for>` and `<input>` fields.
    - Alerts use `<Alert>`. "Rescan Now" becomes "Rescan now".
    - Remove `DialogOptions`. No behaviour or security change.
    - `Settings.razor` is in Web, where `BL0016` is **on**: `Dialog` already guards its interop, and Settings adds none of its own.
29. **`settings.css`.** Rewrite to tokens. Drop the `.mud-button-root` / `.mud-input-outlined-with-label` rules.
30. **`src/JNotes.Web/Components/Layout/AuthLayout.razor`.** Remove `<MudThemeProvider …/>` (tokens are now static CSS, so the static pages get them without it). Update the comment.
31. **`Login.razor`, `Setup.razor`.**
    - `mud-paper mud-elevation-2` becomes `auth-card`.
    - `mud-typography-*` is dropped: use `auth-title` / `auth-subtitle`.
    - Submit buttons are `class="jn-btn jn-btn-primary auth-submit"`. The OIDC anchor is `class="jn-btn auth-secondary-action"`.
    - Inputs are `class="jn-field auth-input"`.
    - Layout: one centred column as in the mockup's `.login`. Keep every label, id, `FormName` and text.
32. **`auth.css`.** Rewrite to tokens: `--bg`, `--text`, `--muted`, `--danger`, `--warning`, `--r-s`, `--border-strong`.
33. **`Error.razor`.** Use plain `<h1>`, `<h2>`, `<h3>` with `class="jn-danger"` where it was `Color.Error`.
34. **Verify Phase C.**
    - Build and format.
    - `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests --filter "FullyQualifiedName~SmokeTests|FullyQualifiedName~RenderModeBoundaryTests"` (the boundary tests still use `.mud-popover-open` for the account menu, which is still MudBlazor here).
    - Manually open `/settings`: open and Esc-close each dialog, refuse the password switch with OIDC off, and save the cleanup days.

### Phase D: Shell (layout, ribbon, sidebar, account menu; removes MudLayout and providers; builds)

35. **`src/JNotes.Client/Layout/MainLayout.razor`.**
    - Remove `@inject IBrowserViewportService`, the `MudThemeProvider`/`MudPopoverProvider`/`MudDialogProvider`/`MudSnackbarProvider` lines, and `MudLayout`/`MudAppBar`/`MudDrawer`/`MudMainContent`.
    - New markup (no JS):
      - `<div class="jn-shell @(_leftCollapsed ? "jn-no-left" : null) @(_mobileNavOpen ? "jn-m-left" : null)" @onkeydown="OnShellKeyDown">`
      - `<nav class="jn-ribbon" aria-label="Ribbon">`: everything inside `<AuthorizeView Context="auth">`, in this order:
        - Toggle-left button (`jn-icon-btn`, `aria-label="Toggle left sidebar"`, `aria-pressed`)
        - New note link (`/notes/new`, `aria-label="New note"`)
        - All notes link (`/`)
        - Shared with me link (`/shared`)
        - Trash link (`/trash`)
        - `<span class="jn-grow">`
        - `<AuthorizeView Roles="Admin" Context="adminAuth">` with the Administration link (`/settings`, Settings icon)
        - `<AccountMenu InRibbon="true" …>`
        - All links are plain `href`s, so the router force-loads across modes.
      - `<aside class="jn-sidebar" aria-label="Notes"><NavMenu … /></aside>`
      - `<div class="jn-main">` containing `<header class="jn-mobile-bar">` (a menu button with `aria-label="Open sidebar"` that sets `_mobileNavOpen = true`, plus the brand link to `/`) and `<main class="jn-page">@Body</main>`.
      - `<div class="jn-scrim" @onclick="CloseMobileNav"></div>` (CSS shows it only when `.jn-m-left` is set below 900px)
      - `</div>`, then the unchanged `#blazor-error-ui`.
    - `OnLocationChanged`: set `_mobileNavOpen = false` unconditionally (it only has an effect below 900px), then refresh Recent as today. Delete the viewport and breakpoint code and its `JSDisconnectedException` catch.
    - `OnShellKeyDown`: Escape closes the mobile overlay.
    - Keep everything else (account lookup, Recent refresh, dispose).
    - **`.jn-shell` is the new "interactive" marker.** Only `MainLayout` renders it, and `MainLayout` renders only in the interactive modes (prerender off). `AuthLayout` must never use the class.
36. **`src/JNotes.Client/Layout/NavMenu.razor`.**
    - Order:
      - Vault header `<div class="jn-vault">`: logo `img/jnotes-logo.png`, "JNotes", and inside `AuthorizeView` the new-note icon link `<a class="jn-icon-btn jn-nav-new" href="/notes/new" aria-label="New note" title="New note">`.
      - Search (inside `AuthorizeView`): `<label class="jn-search"><SvgIcon Search/><input placeholder="Search notes" aria-label="Search notes" @bind="_searchText" @bind:event="oninput" @onkeydown="OnSearchKeyDown" @onclick="ClearSearch"></label>`. Keep `OnSearchKeyDown`'s `forceLoad: RendererInfo.Name != "WebAssembly"`.
      - `<nav class="jn-tree" aria-label="Main navigation">` with `<NavLink class="jn-row" href="" Match="NavLinkMatch.All">All notes</NavLink>`, `<NavLink class="jn-row" href="shared">Shared with me</NavLink>`, `<RecentNotes>` (signed-in only, as today) and the Trash `NavLink` (bottom-anchored).
      - Below 900px only: `<AccountMenu InRibbon="false" …/>` stays the last child, at the bottom.
    - Blazor's built-in `NavLink` adds the `active` class. Style `.jn-row.active` like the mockup's `.row.sel`.
37. **`src/JNotes.Client/Layout/RecentNotes.razor`.** Keep the `<h2 class="jn-nav-recent-heading">Recent</h2>` (sentence case already) and `<div class="jn-nav-recent-list" role="list" aria-labelledby=…>` of `<NavLink class="jn-row jn-row-note" href=… title=…><SvgIcon Name="IconName.FileText"/><span class="jn-row-name">…</span></NavLink>`. `NavLink`'s default `Prefix` match keeps `/notes/{id}/edit` highlighted.
38. **`src/JNotes.Client/Layout/AccountMenu.razor`.**
    - `InAppBar` becomes `InRibbon`.
    - **Ribbon variant:**
      - `<PopoverMenu TriggerClass="jn-avatar jn-account-toggle" AriaLabel="Account menu" TriggerTitle="@DisplayName" Placement="right-end" MenuClass="jn-account-menu">`. The trigger content is `@Initials`.
      - Items:
        - `<div class="jn-menu-header"><span class="jn-account-name">@DisplayName</span></div>`
        - `<a role="menuitem" class="jn-menu-item" href="/account">My account</a>`
        - Inside `<AuthorizeView Roles="Admin" Context="adminAuth">`: `<a role="menuitem" … href="/settings">Administration</a>`
        - `<hr class="jn-menu-sep">`
        - `<form method="post" action="/logout"><button type="submit" role="menuitem" class="jn-menu-item">Sign out</button></form>`
    - **Sidebar variant** (shown below 900px, class `jn-account jn-mobile-only`): the existing toggle button with `aria-expanded`, an avatar `span` and the name. While open it renders `jn-account-link` anchors (My account, Administration for admins) and the same sign-out form. A plain conditional replaces `MudCollapse`.
    - Delete the `d-*` classes. Visibility comes from `.jn-mobile-only { display:none } @media (max-width:900px) { .jn-mobile-only { display:revert } }`.
39. **`src/JNotes.Client/Routes.razor`.** `<p class="pa-4">` becomes `<p class="jn-page-message">`.
40. **`src/JNotes.Web/wwwroot/css/shell.css` (new; replaces `nav-menu.css`).**
    - Grid from the mockup: `grid-template-columns: var(--ribbon-w) var(--left-w) minmax(0,1fr)`. `.jn-no-left` sets column 2 to 0 and hides the sidebar. `height: 100dvh`.
    - `.jn-ribbon`, `.jn-sidebar`, `.jn-vault`, `.jn-search`, `.jn-tree`, `.jn-row`, `.jn-main`, `.jn-page` (scrolls; `max-width` and padding from the mockup's `.doc`), and `.jn-mobile-bar` (hidden ≥ 900px).
    - At `@media (max-width: 900px)`:
      - One column; ribbon hidden.
      - `.jn-sidebar` becomes `position: fixed; width: min(300px, 86vw); display: none`, and `.jn-m-left .jn-sidebar { display: flex }`.
      - Scrim shown with `.jn-m-left`.
      - `.jn-row`/`.jn-icon-btn` at least 40px.
    - Account-widget rules ported from `nav-menu.css` lines 106–176, with tokens.
    - Remove `@import url("nav-menu.css")` from `app.css`, import `shell.css`, and delete `nav-menu.css`.
41. **`src/JNotes.Client/Layout/MainLayout.razor.css`.** The z-index comment becomes "above the shell overlays and dialogs". The value stays 2000 (dialogs and popovers are in the top layer anyway).
42. **`src/JNotes.Web/wwwroot/css/boot.css`.** `body:has(.mud-layout)` becomes `body:has(.jn-shell)`. Colours become `var(--muted)` and `var(--link)` with no fallbacks needed (tokens are static). Update the comment.
43. **`src/JNotes.Client/JNotes.Client.csproj`.** Update the `BL0016` comment: the dual-mode component that uses JS is now `Components/Dialog.razor` (guarded); `MainLayout` uses none.
44. **UI tests for Phase D.**
    - `Infrastructure/UiSession.cs` `GotoInteractiveAsync`: `.mud-layout` becomes `.jn-shell`. Update the doc comment.
    - `BootFailureTests`: both `.mud-layout` become `.jn-shell`.
    - `Infrastructure/Ui.cs`:
      - `NewNoteButton(page)` becomes `page.Locator(".jn-sidebar").GetByRole(AriaRole.Link, new() { Name = "New note", Exact = true })`.
      - Add `public static ILocator Sidebar(IPage page) => page.Locator(".jn-sidebar");`.
    - Scope sidebar links (the ribbon has same-named links, which is a strict-mode violation otherwise):
      - `CreateNoteTests` line 59, `TrashTests` lines 33 and 39, `SessionLossTests` line 52, `RenderModeBoundaryTests` line 43: use `Ui.Sidebar(page).GetByRole(AriaRole.Link, …)`.
      - `CreateNoteTests` Recent icons: `.jn-nav-recent-list a svg`.
    - `AccountTests.SignInAsync` and `SessionLossTests.StartSignedInAsync`: `Expect(Ui.NewNoteButton(page)).ToBeVisibleAsync()`.
    - `AccountTests`:
      - The `.jn-account-toggle-appbar .jn-account-name` text check becomes `Expect(page.Locator(".jn-ribbon .jn-account-toggle")).ToHaveAttributeAsync("title", "Carol")`, in both places.
      - Opening the menu: `page.Locator(".jn-ribbon .jn-account-toggle").ClickAsync()`, then `page.GetByRole(AriaRole.Menuitem, new() { Name = "My account", Exact = true })` / `"Administration"`.
    - `RenderModeBoundaryTests` line 36–37: the same menu change.
    - `NewNoteButtonTests` line 23: `.jn-nav-new .mud-menu, .jn-nav-new .mud-button-icon-end` becomes `.jn-sidebar [popover], .jn-nav-new[aria-haspopup]`, count 0.
    - `SearchTests` line 35 and `SessionLossTests` line 31: `GetByPlaceholder("Search", Exact)` becomes `GetByRole(AriaRole.Textbox, new() { Name = "Search notes" })`.
    - `ResponsiveTests`:
      - Rename to `Sidebar_closes_after_New_note_on_a_narrow_viewport`.
      - `drawer = s.Page.Locator(".jn-sidebar")`.
      - Open it with `GetByRole(AriaRole.Button, new() { Name = "Open sidebar" })` when `!await drawer.IsVisibleAsync()`, expect `ToBeVisibleAsync()`, click `Ui.NewNoteButton`, then expect `drawer` `ToBeHiddenAsync()`.
      - Update the comment: the breakpoint is now 900px.
45. **Verify Phase D.**
    - Build and format.
    - Run the full UI suite: `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests`.

### Phase E: Remove MudBlazor (builds; the full suite is green)

46. **Packages.** Delete the `MudBlazor` `PackageReference` from `src/JNotes.Client/JNotes.Client.csproj` and `src/JNotes.Web/JNotes.Web.csproj`.
47. **`src/JNotes.Client/Program.cs`.** Remove `using MudBlazor.Services;` and `builder.Services.AddMudServices();`.
48. **`src/JNotes.Web/Program.cs`.** Remove line 29 `using MudBlazor.Services;` and line 140 `builder.Services.AddMudServices();`.
49. **Usings.** Remove `@using MudBlazor` and `@using JNotes.Client.Theme` from both `_Imports.razor` files.
50. **Theme folder.** Delete `src/JNotes.Client/Theme/JNotesTheme.cs` and the empty `Theme` folder.
51. **`App.razor`.** Remove the MudBlazor `<link>` and `<script>`. Keep `data-theme="dark"` and its comment.
52. **`src/JNotes.Web/wwwroot/css/base.css` (new; imported in `app.css` directly after `tokens.css`).** Element rules from the mockup:
    - `*{box-sizing:border-box}`
    - `html,body{margin:0;height:100%}`
    - `body{background:var(--bg);color:var(--text);font:13px/1.45 var(--font-ui)}`
    - `button,input,textarea,select{font:inherit;color:inherit}`
    - `a{color:var(--link)}`
    - `:focus-visible{outline:2px solid var(--link);outline-offset:1px}`
    - `h1:focus{outline:none}` (moved from `blazor-template.css`)
    - Note text is `.markdown-preview` at 16px/1.65 with a 700px measure, in `markdown-preview.css`.
53. **Remaining CSS to tokens.**
    - `markdown-preview.css`: `--mud-palette-primary` becomes `--link` (links) and `--accent` (checkbox `accent-color`). `--mud-palette-background-gray` becomes `--bg-side`. `--mud-palette-lines-default` becomes `--border`. `--mud-palette-text-secondary` becomes `--muted`. `--mud-default-borderradius` becomes `--r-s`. Keep every `.contains-task-list` / `.task-list-item` rule (`MarkdownRendererTests` and the UI tests depend on them).
    - `mermaid.css`: `--mud-typography-default-family` becomes `--font-mono`.
    - `autofill.css`: use `--text`.
    - `variables.css`: drop the MudBlazor comment; `--jnotes-font-mono` becomes an alias of `--font-mono` (or replace its uses).
    - `blazor-template.css`: validation colours become `--success`/`--danger`.
54. **Fonts.** Delete `src/JNotes.Web/wwwroot/css/fonts.css` and its `@import`. **Keep** `wwwroot/lib/roboto/*` (PDF export, `PdfExportAssets.Fonts`). Do not touch `note-pdf.css`.
55. **`tests/JNotes.UiTests/SmokeTests.cs` line 18.** Replace `"/_content/MudBlazor/MudBlazor.min.css"` with `"/js/ui.js"`.
56. **Grep gates** (each must return nothing outside `bin/`, `obj/` and `wwwroot/lib/`): `rg -n -i "mudblazor|mud-|--mud|Icons\.Material|IDialogService|IBrowserViewportService|JNotesTheme" src tests`.
57. **Verify Phase E.**
    - `dotnet restore JNotes.slnx`, `dotnet build JNotes.slnx`, `dotnet format JNotes.slnx --verify-no-changes`.
    - `dotnet test JNotes.slnx` and `JNOTES_UI_TESTS=1 dotnet test tests/JNotes.UiTests`.
    - `docker compose build`, then in a real browser or with `curl -H "Accept-Encoding: br" -I` check that `/_framework/blazor.web.js`, `/_framework/dotnet.js` and `/js/ui.js` return `content-encoding: br` (CLAUDE.md "Docker build gotcha").

### Phase F: Docs

58. **`CLAUDE.md`** (with the user's approval; see Open questions).
    - "UI is MudBlazor" becomes "UI is our own components":
      - Tokens in `tokens.css` (dark and light, accent block); `base.css` and `controls.css`; `JNotes.Client/Components/` (`SvgIcon`/Lucide, `Dialog`, `ConfirmDialog`, `PopoverMenu`, `Combobox`, `Alert`); `ui.js`.
      - Native `<dialog>`/`popover` and how focus, Esc and backdrop work.
      - The `@key` rebuild rule now applies to native `<select>`/checkbox.
    - Theme paragraph: tokens are static CSS; still dark-only (`data-theme="dark"`).
    - Render-mode section: `.jn-shell` replaces `.mud-layout` as the interactive marker; `IBrowserViewportService` is gone from the dual-mode service list; `Dialog` is the dual-mode JS user that keeps the `JSDisconnectedException` guard.
    - Sidebar section: rewrite for ribbon, vault header and sentence-case labels (the account widget now lives in the ribbon ≥ 900px and the sidebar bottom below).
    - Static-SSR note: no Mud classes; tokens apply without a provider.
    - Package pins: remove MudBlazor 9.14.0.
    - CSS section: the new files; `nav-menu.css` and `fonts.css` are gone; Roboto is kept only for the PDF.
    - Tests section: `.jn-shell` and the new selectors.
59. **`README.md`** line 77: "MudBlazor (Material design)" becomes "a hand-built Obsidian-style interface (no UI framework)".
60. **`docs/development.md`** lines 32–41: describe the tokens, components and CSS files. Roboto is vendored only for PDF export.

## Tests to add or update
- **UI (`tests/JNotes.UiTests`):** the updates in steps 26 and 44 (selectors, menus, combobox options, native selects, `.jn-shell`, sidebar scoping) and step 55 (`SmokeTests`). Add these:
  - `ShellTests.Dialog_closes_on_Escape_and_returns_focus`: open the NoteView share dialog, press Escape, expect `dialog[open]` count 0 and the Share button focused.
  - `ShellTests.Account_menu_is_keyboard_operable`: focus `.jn-ribbon .jn-account-toggle`, press Enter, expect the "My account" menuitem focused, ArrowDown moves to the next item, Escape closes.
  - `ShellTests.Tag_combobox_works_by_keyboard`: on `/notes/new`, type a new tag, ArrowDown to the "Add new tag" option, Enter, expect a `.jn-tag` with the text.
  - `ShellTests.Administration_dialogs_open_in_the_circuit`: as admin on `/settings`, click "Edit profile" on bob's row, expect `dialog[open]` with "Edit profile for bob", then Escape. No server error log.
- **Architecture (`tests/JNotes.ApiTests/ArchitectureTests.cs`):** add a `[Theory]` asserting that neither `JNotes.Client` (`typeof(JNotes.Client.ClientServiceCollectionExtensions)`) nor `JNotes.Web` (`typeof(Program)`) references an assembly whose name starts with `MudBlazor`. Reuse the same walker.
- **Unit:** none needed (no new pure logic).
- **Unchanged and must stay green:** `dotnet test tests/JNotes.Tests` (including `MarkdownRendererTests`, `PdfMarkdownRendererTests`) and `dotnet test tests/JNotes.ApiTests`.

## Manual verification (for the tester)
Use a throwaway instance, never the `jnotes` DB or `App_Data`. Use `scripts/scratch-app.sh up` if it exists (UNVERIFIED: it is not in the repo at the time of writing; the scratch admin convention is `admin` / `admin@example.com` / `Test1234`). Otherwise run, from the repo root:

```bash
export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5231
export POSTGRES_HOST=localhost POSTGRES_PORT=5432 POSTGRES_USER=jnotes POSTGRES_PASSWORD=jnotes POSTGRES_DB=jnotes_manual_ui
export NOTES_PATH=/tmp/jnotes-manual/notes DATA_PROTECTION_KEYS_PATH=/tmp/jnotes-manual/keys OLLAMA_URL= GOTENBERG_URL=http://localhost:3000
dotnet run --project src/JNotes.Web --no-launch-profile
```

1. Open `http://localhost:5231/`, which goes to `/setup`. The page is dark, one centred column, and DevTools shows no `MudBlazor` requests. Create the admin, then sign out and back in at `/login`.
2. `/`: the ribbon is on the left (toggle, New note, All notes, Shared with me, Trash, then Administration and the avatar at the bottom), the sidebar has the vault header, "Search notes", All notes, Shared with me, Recent and Trash. Labels are sentence case and nothing is uppercase.
3. Avatar menu: it opens to the right of the ribbon. Arrow keys move between items, Esc closes it and focus returns to the avatar. "Administration" does a full load to `/settings`; from there, "All notes" does a full load back.
4. `/settings`: every section is present.
   - Toggle password sign-in with OIDC unset: you get the refusal message and the switch snaps back.
   - Set the cleanup days to 400, Save: an error appears. Set them to 7, Save: it succeeds.
   - Edit profile, Reset password and Delete dialogs: each opens, Esc closes it, a backdrop click closes it, and Tab stays inside the dialog.
5. Create a note: title, tag via keyboard (type, ArrowDown, Enter), body with a task list and a mermaid fence. The preview renders. Image button: pick a PNG, then pick the same PNG again; both insert. Save opens the view.
6. View: Share dialog. Add a second user with "Can edit", then change them to "View only". Remove them. Done.
7. Delete opens a confirm with focus on Cancel. Enter cancels; clicking Delete trashes the note. In Trash: Restore, then "Delete forever" with a confirm.
8. Narrow the window below 900px: the ribbon disappears and the mobile bar shows a menu button. It opens the sidebar overlay with the account section at the bottom (My account, Administration, Sign out). The scrim or Esc closes it, and navigating closes it.
9. Keyboard-only pass over the whole flow: focus rings are visible everywhere.
10. Export PDF (with `jnotes-debug-pdf` running): the PDF is still light and in Roboto.
11. Clean up: stop the app, run `docker exec jnotes-debug-db psql -U jnotes -d jnotes -c 'DROP DATABASE "jnotes_manual_ui" WITH (FORCE);'` and `rm -rf /tmp/jnotes-manual`.

## Risks and edge cases
- **Dialog ref lifetime.** A `close` event after disposal invokes a disposed `DotNetObjectReference`, which logs a console error and fails UI tests. `detachDialog` must run in `DisposeAsync` before the ref is disposed.
- **`ConfirmDialog` in `NavigationLock`.** `ConfirmLeaveAsync` awaits the dialog. If the page re-renders while waiting, the dialog must not be torn down: it lives outside the `@if` chain. The `/login` short-circuit stays first.
- **Native select or checkbox after a refused change** keeps the user's DOM value unless the `@key` bumps. Keep both `_securityVersion` and `Version`.
- **Popover menu and client-side navigation.** Without the item-click `hidePopover()` in `ui.js`, the account menu stays open after "My account" (WASM to WASM). Covered by the new keyboard test plus a manual check.
- **Combobox list inside `<dialog>`.** Clipping is avoided only with `.jn-dialog { overflow: visible }`; check the share dialog on a short viewport.
- **Popover and `<dialog>` support:** Chromium 114+, Safari 17+, Firefox 125+. Acceptable for a self-hosted app; note it in `docs/development.md`.
- **Strict-mode locator collisions.** The ribbon duplicates "New note", "All notes", "Shared with me" and "Trash". Every test must scope to `Ui.Sidebar` or `.jn-ribbon`.
- **`.jn-shell` must appear only when interactive.** If anyone adds it to `AuthLayout` or static markup, `GotoInteractiveAsync` stops proving interactivity.
- **Mixed visuals during Phases B–D** (MudBlazor CSS still loaded) are expected. Ship only after Phase E.
- **Docker:** no Dockerfile change. Still verify the WASM bundle is served after `docker compose build` (gotcha in CLAUDE.md).

## Open questions
**Resolved 2026-12-05: the user approved every recommended default below, including editing `CLAUDE.md` in the docs phase.**

- **Accent colour.** Recommended default: violet, darkened just enough for AA with white text (≈`#6d55d9`). It is a three-line change in `tokens.css` either way.
- **Edit CLAUDE.md (Phase F)?** Recommended default: yes, with the user's explicit approval. If not approved, skip it and flag that the file is stale.
- **Users list layout.** The design asks for setting rows, but the user list has six columns. Recommended default: keep a styled `.jn-table` for users and use setting rows everywhere else.

## Out of scope
- Tag tree, view header with breadcrumb and more menu, right sidebar, status bar, the Source/Reading merge, theme switching and persistence: all in `2-obsidian-shell.md`.
- `src/JNotes.Core/Export/**` (`note-pdf.css`, `NotePdfDocumentBuilder.cs`), `PdfMarkdownRenderer`, `wwwroot/lib/**` (including the Roboto files), `mermaid-preview.js` logic.
- Any API, Core, EF model or migration change.
- Historical `docs/plans/*.md`. The `jnotes-debug-*` containers and the user's `jnotes` database and `App_Data`.
