# Agent access (MCP)

JNotes can let each user connect **their own** AI agent (Claude Code, Cursor, a script) to their notes through an [MCP](https://modelcontextprotocol.io) server. JNotes runs no model and holds no model credentials: the agent brings its own, and JNotes only decides what that agent may see and do.

> **Status.** This release adds the first half: **personal access tokens**, which you create and revoke under **My account → Connected agents**. The `/mcp` endpoint that accepts them, and the tools an agent calls, arrive in the next change. Until then a token can be created and listed but nothing accepts it yet.

## Turning it on

Agent access is **off** unless the server sets `MCP_ENABLED=true` (any casing; anything else, including unset or blank, is off). With it off, **My account** has no *Connected agents* button, the page says the feature is off, and the token endpoints don't exist. See [Configuration](configuration.md). In Docker, put `MCP_ENABLED=true` in your `.env` file (the compose files pass it through, empty by default), then run `docker compose up -d` again.

## Creating a token

1. Open **My account → Connected agents**.
2. Give the token a **name** (for example the agent or machine that will use it, up to 100 characters).
3. Choose its **access**: **Read only** or **Read and write**. The scope is enforced by the server, not just hidden.
4. Choose when it **expires**: 30 days, **90 days** (the default), 1 year or never.
5. Prove it is you: enter your **current password**. An account without a password (OIDC only) has no password to check, so it needs a sign-in from the last 10 minutes instead; the page offers **Sign in again** when it doesn't have one. A stolen browser session therefore can't mint a long-lived credential.
6. Click **Create token**. The secret is shown **once**, with a copy button and a ready-to-paste command. It can't be shown again: JNotes keeps only a hash. If you lose it, revoke the token and create another.

A token looks like `jnt_` followed by 43 characters. The fixed prefix lets secret scanners recognise a leaked one. You can hold at most **10** tokens at a time.

## Revoking tokens

The same page lists your tokens with their name, access, when they were created, when they were last used (updated at most once a minute) and when they expire; expired ones are marked. **Revoke** deletes a token for good, and anything using it stops working at once.

Other things that end tokens:

- **Deleting your account** deletes your tokens.
- **An administrator resetting your password** deletes all your tokens (it also signs you out everywhere).
- **Changing your own password** keeps them: an agent you set up shouldn't break because you rotated a password. Revoke them yourself if you want them gone.

You only ever see and revoke your own tokens.

## Security model

- The secret is 256 bits from a cryptographic random generator. Only its SHA-256 is stored, and a fast hash is right for a secret that long and random (unlike a password). The secret is never logged.
- Every use re-reads the token and its account, so a revoked or expired token, a deleted user or a changed role takes effect on the next request. The role comes from the live account, not from the token.
- A token is a bearer credential on its own scheme (`Authorization: Bearer jnt_…`) used only by the MCP endpoint. It does **not** authenticate the web app's `/api` or any page, and the browser session cookie does not authenticate the MCP endpoint.
- A token is not a sign-in: it never counts as a recent sign-in, so it cannot be used to create more tokens.
- Treat a token like a password. Anyone holding a token can do what it allows as you, until it expires or is revoked. JNotes doesn't terminate TLS, so put it behind HTTPS before using tokens over a network, and keep tokens out of shell history and shared configuration where you can.
- There is no per-IP restriction and no audit log screen yet.

## What comes next

The next change adds the `/mcp` endpoint (streamable HTTP) with read-only tools to search and read your notes, and later a small set of narrow write tools for read/write tokens. This page will grow to cover connecting clients and the tools.
