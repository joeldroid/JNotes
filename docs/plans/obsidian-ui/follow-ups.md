# Obsidian UI: follow-ups

Requested by the user on 2026-12-05, to be planned after `1-remove-mudblazor.md` and `2-obsidian-shell.md` are done.
Neither is part of those two plans.

1. **Remember the workspace across reloads:** which sidebars are open or collapsed, expanded tree folders, and
   the notes already open in tabs. This implies **tabs for open notes**, which are out of scope in the current plans.
2. **A page that lists notes by tag.** Once it exists, make the breadcrumb tags on a note link to it. Note that
   `NoteSearchQuery.Tag` is an exact, case-sensitive match today, while the tag tree merges case and nests on `/`.

## Smaller items noticed during testing (2026-12-05), not scheduled

- The breadcrumb shows the note's own tag spelling ("Home / garden") where the tree folder merges case ("home").
  Plan 2 contradicts itself here; settle it when the breadcrumb becomes links.
- In Reading below 900px, picking an outline entry closes the overlay and keyboard focus falls back to the page body.
- The README screenshots and captions still show the old UI.
- A comment in `src/JNotes.Core/Data/JNotesDbContext.cs` still says "Rescan Now".
