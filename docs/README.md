# JNotes documentation

Back to the [project README](../README.md).

**Getting started**

- [Running locally](running-locally.md) — .NET SDK setup, PostgreSQL, first run
- [Running with Docker](docker.md) — compose setup, volumes, file permissions
- [Configuration](configuration.md) — every environment variable, Data Protection keys, backups

**Using JNotes**

A few things that aren't obvious from the screen:

- **Folders are tags.** The sidebar shows a folder for every tag, and a `/` nests them: a note tagged `home/renovation` is
  under `home`, then `renovation`. A note with two tags is in both folders; notes without a tag are under **Untagged**.
  Folders merge regardless of upper and lower case. Click a tag on a note, or a folder in its breadcrumb, to see every
  note under it, sub-folders included (**All tags** in the sidebar lists them all).
- **Reading and source.** A note opens for reading. **Ctrl/Cmd+E**, or the button above the note, switches to the markdown
  source and back.
- **Tabs.** A click opens a note in the current tab; **Ctrl/Cmd+click** or a middle-click opens it in a new one, in the
  background. New tabs always open at the right end, and when the tabs no longer fit, opening one closes the leftmost tab
  you aren't on. (**Shift+click** or the right-click menu still opens a browser tab.) Close a tab with its **×** or a
  middle-click. The sidebars, open folders and tabs are remembered in this browser, separately for each user, until you
  sign out. The tabs are hidden on narrow screens. Every page other than a note (the lists, search, Trash, tags, My
  account, Administration) shares one tab at the start of the strip. It follows the page shown and can be closed with
  its **×**, except when it is the only tab. Search text and tag names aren't remembered across reloads, only which page
  it was on.
- **Theme.** Choose **Match system**, **Light** or **Dark** under **My account → Appearance**, or use the theme button at the
  bottom of the sidebar. The choice follows your account.

- [Authentication](authentication.md) — first-run setup, users, OIDC (incl. Authentik setup)
- [Sharing notes](sharing.md) — Read/Edit sharing
- [Note file format](file-format.md) — the on-disk markdown and front matter

**Optional features**

- [PDF export](pdf-export.md) — Gotenberg
- [Agent access (MCP)](mcp.md) — personal access tokens for your own AI agent

**Contributing**

- [Development](development.md) — project layout, styling, tests, CI
- [`plans/`](plans/) — design notes for past changes
