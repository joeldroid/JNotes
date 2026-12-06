# Obsidian UI: follow-ups

Requested by the user on 2026-12-05, to be planned after `1-remove-mudblazor.md` and `2-obsidian-shell.md` are done.
Neither is part of those two plans. The first has since been done.

1. **Done** ([`3-note-tabs-and-workspace.md`](3-note-tabs-and-workspace.md)). **Remember the workspace across reloads:**
   which sidebars are open or collapsed, expanded tree folders, and the notes already open in tabs. This implied **tabs for
   open notes**, which were out of scope in the first two plans.
2. **Done** ([`4-notes-by-tag-page.md`](4-notes-by-tag-page.md)). **A page that lists notes by tag**, with the breadcrumb
   tags and Reading's tag chips on a note linking to it. `NoteSearchQuery.Tag` is an exact, case-sensitive match, while the
   tag tree merges case and nests on `/`, so the page filters with the tree's rule in the browser instead.

## Smaller items noticed during testing (2026-12-05), not scheduled

- The breadcrumb shows the note's own tag spelling ("Home / garden") where the tree folder merges case ("home").
  Plan 2 contradicts itself here. **Resolved** (plan 4): settled: own spelling in the breadcrumb, merged label on the tag
  page and in the tree.
- In Reading below 900px, picking an outline entry closes the overlay and keyboard focus falls back to the page body.
- The README screenshots and captions still show the old UI.
- A comment in `src/JNotes.Core/Data/JNotesDbContext.cs` still says "Rescan Now".

## From the code review before the pull request (2026-12-06), not fixed

- **Fixed** ([`3-note-tabs-and-workspace.md`](3-note-tabs-and-workspace.md), step 2.1): typing done while an autosave
  request was in flight could be lost if the user left the note before the next debounce, because the finished save cleared
  `_hasUnsavedChanges`, so nothing was flushed.
- Move to Trash drops typing still in a debounce window (older than this work), and navigates to the list even if
  another note was opened while the request was running.
- Restoring from Trash doesn't refresh the tag tree or its counts straight away.
- Each pause while typing a title reloads the whole note list to rebuild the tag tree.
- An image upload still running when the shown note is swapped can lose its link. Tabs make swapping routine, so this is
  more likely now.
- Leaving the editor can briefly render the outgoing note in Reading. Also seen more often with tabs.
- A few comments still name removed or changed things (`NoteView` in the export code, the BL0016 note in
  `JNotes.Client.csproj`).

## From implementing tabs and the workspace (2026-12-06), not fixed

- A Ctrl/Cmd+click that arrives before a plain click's navigation has gone through, on the note that navigation is
  replacing, opens nothing: at that moment the note is still in the active tab, where such a click does nothing. Reproduced
  only with events sent back to back (in the same script task, or queued input); a timer of 0 ms or more was already too
  late. Closing the gap means tracking navigations in flight in `MainLayout`.
- One tab missing from a batch of 17 scripted Ctrl+clicks 250 ms apart, seen once in testing, is **unexplained**: the case
  above fits only if the first click came in the same burst as the plain click and was on the note being replaced. Not
  reproduced otherwise (repeated batches right after a plain click, with and without a tree reload during them). The tree
  loses no tab opened during a session, and eviction (then only above 20 tabs; now also when the strip is full, which
  those batches did not reach) closes only tabs to the left. A tree reload that adds a tag folder does
  recreate the links of the folders after it (as before tabs), but a script clicking such a stale element makes the browser
  load the note, which is not a silently missing tab. `workspace.js` swallows a failed `OpenNoteInNewTab` call, so the lack
  of a console error doesn't rule one out.
- A new tab closes the leftmost ones when the strip is full (plan 3, decision 1), but not from Administration (`/settings`'
  circuit, although the capacity could be measured there) and not for what a page load recreates, such as New note from
  Administration, which loads `/notes/new` afresh. A New note or appended note is measured at the width of the click, so
  from a list page the right sidebar then narrows the strip and tabs may overflow until the next new tab, which closes as
  many as needed. A tab added by Back/Forward (no click) is measured when it renders, with the sidebar.
- `blazor.web.js` writes to `localStorage` without catching errors, so a browser whose storage throws on write can log a
  page error from the framework itself.
