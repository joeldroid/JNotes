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
  Folders merge regardless of upper and lower case.
- **Reading and source.** A note opens for reading. **Ctrl/Cmd+E**, or the button above the note, switches to the markdown
  source and back.
- **Theme.** Choose **Match system**, **Light** or **Dark** under **My account → Appearance**, or use the theme button at the
  bottom of the left ribbon (in the sidebar's account section on a narrow screen). The choice follows your account.

- [Authentication](authentication.md) — first-run setup, users, OIDC (incl. Authentik setup)
- [Sharing notes](sharing.md) — Read/Edit sharing
- [Note file format](file-format.md) — the on-disk markdown and front matter

**Optional features**

- [PDF export](pdf-export.md) — Gotenberg
- [Auto-tagging](auto-tagging.md) — Ollama

**Contributing**

- [Development](development.md) — project layout, styling, tests, CI
- [`plans/`](plans/) — design notes for past changes
