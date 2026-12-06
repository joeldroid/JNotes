# Obsidian-style UI: design spec

Clickable mockup: [`mockup.html`](mockup.html) (open it in a browser; the black strip at the top switches
screen, theme and accent and is not part of the product). This file records the decisions; the mockup shows them.

## Decisions taken

| Topic | Decision |
|---|---|
| UI library | MudBlazor is removed. Own Razor components and hand-authored CSS, no Sass or CSS build step. |
| Editor | Source / Reading toggle: one full-width pane. Editing is the native `<textarea>`; Ctrl/Cmd+E switches. No split preview, no Live Preview. |
| Right sidebar | In scope: outline, details, sharing. |
| Left sidebar | Tag tree. Tags act as folders; `a/b` nests. Plus All notes, Shared with me, Untagged, Trash. No storage change. |
| Themes | Dark and light, defaulting to the system setting, with a per-user choice. |
| Out of scope | Quick switcher / command palette, wikilinks and backlinks, graph, real folders. (Tabs came later: [`3-note-tabs-and-workspace.md`](3-note-tabs-and-workspace.md).) |
| Accent | Violet (`#6d55d9`). |
| Shared notes in the tag tree | Included, under the owner's tags, with a "shared" icon. |
| Breadcrumb | Links to the tag page ([`4-notes-by-tag-page.md`](4-notes-by-tag-page.md)); the note's own tag spelling. |
| Administration user list | Stays a styled table. |
| Sidebar and folder state across reloads | Done in [`3-note-tabs-and-workspace.md`](3-note-tabs-and-workspace.md). |

## Principles

- The note is the page. Chrome stays flat, grey and quiet; the only saturated colour is the accent
  (links, tags, primary action, focus).
- Panes are separated by 1px borders and a one-step background change. No cards, no elevation except on
  menus and dialogs.
- Sentence case everywhere. No all-caps labels (today's "RECENT" and uppercase buttons go).
- Native elements first: `<textarea>`, `<dialog>`, `<button>`, `<input type="checkbox">`.

## Tokens

| Token | Dark | Light |
|---|---|---|
| `--bg` (note pane) | `#1e1e1e` | `#ffffff` |
| `--bg-side` (ribbon, sidebars, status bar) | `#262626` | `#f5f5f5` |
| `--border` | `#363636` | `#e2e2e2` |
| `--text` | `#dadada` | `#222222` |
| `--muted` | `#a8a8a8` | `#595959` |
| `--danger` | `#fb7a7a` | `#c62828` |
| `--faint` (counts, times) | `#949494` | `#6b6b6b` |
| `--accent` (violet) | `#6d55d9` | `#6d55d9` |
| `--link` (violet) | `#a894ff` | `#6246d6` |

The full set, including the other accents, is at the top of `mockup.html`. Text colours must meet WCAG AA
(4.5:1) on the surface they sit on. Violet and `--faint` were darkened or raised from the first draft to pass;
`1-remove-mudblazor.md` adds warning, success and info colours, which the table does not list.

## Type

- Interface: system UI stack, 13px. Nothing is downloaded, which also trims first load.
- Note text: the same stack at 16px / 1.65, measure capped at 700px.
- Note title: 28px, 700.
- Editing pane and code: system monospace stack.
- Vendored Roboto stays only if PDF export still needs it.

## Layout

```
+--+-------------+-----------------------------------+-----------+
|R | JNotes  + x |  home / renovation / Note   e . | | Outline   |
|i | [ search  ] |                                   |  ...      |
|b | All notes   |      Note title                   | Details   |
|b | Shared      |      Tags  (a) (b)                |  ...      |
|o | > Recent    |      -------------------          | Sharing   |
|n | v home      |      body, max 700px, centred     |  ...      |
|  |   v renov.. |      column, text left aligned    |           |
|  |     note    |                                   |           |
|o |   Trash     +-----------------------------------+-----------+
|@ |             |                   All changes saved  74 words |
+--+-------------+-----------------------------------------------+
 44     264                      fluid                    260
```

- **Ribbon:** toggle left sidebar, new note, all notes, shared with me, trash; bottom: theme, Administration
  (admins only), account menu (My account, sign out).
- **Left sidebar:** vault header with new note and collapse all; search box (Enter searches, results in the
  main pane, as today); tree. A note with several tags appears under each. "Recent" is a collapsed section.
- **View header:** breadcrumb, read/edit toggle, "more" menu (Share, Export PDF, Move to Trash, or Leave for a
  recipient), right sidebar toggle.
- **Note pane:** title, tags row, then body. In edit mode the formatting toolbar sits above the textarea.
- **Right sidebar:** outline (click scrolls), details (updated, created, access), sharing. Only on note pages.
- **Status bar:** save state and word count on notes; note count on lists.
- **Lists** (all notes, search, shared, trash): keep the relative-date groups, as flat rows.
- **Administration and My account:** setting rows (label and explanation left, control right). The mockup shows
  only part of Administration; every existing section and function stays. My account gains the theme choice.
- **Sign in / setup:** one centred column, still static SSR.
- **Below 900px:** ribbon hidden; both sidebars become overlays opened from the view header; touch targets 40px.
  The plan must keep every ribbon action (including theme, account, sign out) reachable on a narrow screen.

## Icons

Inline SVG, 16px, 1.75 stroke, `currentColor`. The mockup's shapes are placeholders; a vendored subset of an
openly licensed set such as Lucide (ISC) is acceptable.
