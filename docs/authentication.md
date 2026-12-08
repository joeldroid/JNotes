# Authentication

**First run:** with no users yet, every page redirects to a setup screen where you choose the
admin's username and password. That account can then manage everyone else from
**Administration** in the account menu or the gear at the bottom of the left ribbon (only visible to admins) — create additional users,
reset a password, or delete an account. Deleting a user never deletes their notes: the folder is
moved to `notes/deleted/<user-id>/` rather than removed, and the account itself is deleted. There's
no "restore" button yet — put the folder back and re-create the account by hand if you need to.

**Each user needs a password, an email (for OIDC), or both** — set when they're created. There's
no self-service password reset or invite email (JNotes has no mail-sending capability); an admin
sets or resets a password directly, and anyone can change their own from **My account** (click your initials at the bottom of the left ribbon, or your name in the sidebar on a narrow screen).
An admin can't reset their own password from Administration (the button is disabled on their own row); they change it from My account like everyone else.

**If an admin forgets their password:**

- *Another admin exists:* that admin resets it from **Administration**.
- *Only one admin, but they can still get in some other way* (a browser that is still signed in, or an OIDC sign-in if
  OIDC is configured and the account is linked): add a second user with the **Admin** role under Administration, sign in as
  that user, and reset the first admin's password from there.
- *Only one admin, signed out, and no OIDC:* there is no recovery path in the application, because JNotes has no
  password-reset email and no command-line reset. The only way back in is editing the PostgreSQL database directly, which is
  not documented or supported. Keep a second admin account as a standing fallback.

**OIDC** is optional and configured with the `OIDC_AUTHORITY`/`OIDC_CLIENT_ID`/`OIDC_CLIENT_SECRET`
env vars (see [Configuration](configuration.md)) — once set, a "Sign in with …" button appears on the login page.
Accounts aren't auto-created from OIDC: an admin creates the user first with their email set, and
that account links to the IdP automatically the first time they sign in with a matching email.
Once OIDC is configured, an admin can turn password login off entirely from
Administration → Security (refused if OIDC isn't configured, so you can't lock everyone out).

## Sessions, the API and revalidation

Signing in sets one cookie, used by every part of the app. The notes UI runs in your browser and talks to a private
same-origin `/api`; each write request also carries an anti-forgery token (the `X-CSRF-TOKEN` header) that the page
fetches from `/api/session` at start-up, and a request without a valid one is refused. Nothing else is exposed: there are no API
endpoints for user management or settings, those exist only on the Administration page.

The account is re-checked on **every** API request, so deleting a user or changing their role takes effect on that person's next
action in an open tab, which is then sent to the login page. The redirect carries the page you were on as `returnUrl` (an
absolute path on this site, with its query string), except from the home page, which gives a plain `/login`. (Administration, an open server connection, re-checks on a timer.)
Changing a password signs out every other session of that account, and keeps the one you changed it from. An admin resetting a
user's password signs that user out everywhere and deletes their [agent access tokens](mcp.md) (changing your own password keeps yours). A user who has only OIDC (no password yet) and wants to set a first password is first sent
back to the identity provider to sign in again (a sign-in within the last 10 minutes is required), so a stolen session cookie can't be turned
into a permanent password. This relies on the provider honouring the re-prompt JNotes requests (`prompt=login`, `max_age=0`) or sending an
accurate `auth_time`; a provider that sends neither counts a silent single-sign-on round trip as fresh. After upgrading to the version that
introduced this, every existing session is invalid once, so everyone signs in again.

## Password-attempt limits

JNotes limits password guessing at the three places that check a password: signing in at `/login`, the current-password check when
you change your own password, and the current-password check when you create an [agent access token](mcp.md).

- **Per account: 10 failed attempts in 15 minutes.** The window starts at the first one. The three places share one count.
  After the tenth failure the password is not checked at all until the window ends, so **even the correct one is refused**. A
  correct password before that clears the count. Usernames that don't exist are counted and refused the same way.
- **Per client address: 50 failed sign-ins in 15 minutes** at `/login`, across all usernames. IPv6 addresses are counted by their
  `/64`. This limit applies to **public addresses only**: loopback, private (RFC 1918), carrier-grade NAT (`100.64.0.0/10`),
  link-local and unique-local addresses are not limited by address (the per-account limit still applies to them).
- A refused request gets **429 Too Many Requests** with a `Retry-After` header (seconds), and the page says "Too many failed
  sign-in attempts. Try again in N minutes."
- Signing in with OIDC is not limited, and neither is the first-run `/setup`. People who are already signed in stay signed in.

**Behind a reverse proxy**, JNotes sees the proxy's address for everyone, which is normally private, so the address limit is off.
Set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` and have the proxy send `X-Forwarded-For` (a hand-written nginx config needs
`proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;`) so the limit sees the real client. Then **don't also publish the
app's port directly**: that setting trusts the header from any sender, so someone who can reach JNotes without going through the
proxy can fake it, avoiding the address limit or using up another address's. The per-account limit can't be avoided that way.
Only the last address in the header is read, so with two proxies in a row (a CDN in front of your reverse proxy, say) the inner one
must pass on the real client's address, or everyone behind one CDN server shares a count. Docker's userland proxy and tunnels can
also hide the real address, which leaves only the per-account limit.

**The trade-off: someone who knows a username can keep it locked out** of password sign-in by sending 10 wrong guesses every 15
minutes. OIDC sign-in still works for that person, and so do sessions that are already open. The block ends when the window does,
and **an admin resetting the user's password** (Administration) clears it at once. That reset doesn't help **the only admin**:
you can't reset your own password, and a locked-out admin can't sign in to do it. On an instance with one admin and no OIDC the
ways out are to wait for the window to end (after stopping the guessing, for example at the proxy) or to **restart the app**.

The counts are kept in memory, so a restart clears them. A flood of made-up usernames can't block anyone: existing accounts are
counted separately from names that don't exist, and only the latter are capped (at 50,000, after which the oldest is forgotten).
If the instance is reachable from the internet, a rate limit in your reverse proxy is still worthwhile.

### Redirect and sign-out safety

- After sign-in (password or OIDC) JNotes only follows a `returnUrl` that is a path on the same site (it must start with a single
  `/`). An absolute URL, `//host`, a backslash or a control character is ignored and you land on the home page, so a crafted
  sign-in link cannot send you to another site.
- `POST /logout` refuses a post that the browser reports as coming from another site (`Sec-Fetch-Site` other than
  `same-origin`/`none`): it redirects home and leaves you signed in. The auth cookie is also `SameSite=Lax`.

## Setting up OIDC with Authentik

[Authentik](https://goauthentik.io) works with JNotes' OIDC support out of the box. JNotes uses the
authorization-code flow with PKCE and requests the `openid`, `email` and `profile` scopes, which Authentik
provides by default. Menu names below follow current Authentik releases and may differ slightly in older ones.

### 1. Create the provider and application in Authentik

1. In the Authentik admin interface go to **Applications → Applications → Create with Provider**.
2. **Application:** give it a name (e.g. `JNotes`); note the **slug** it generates (e.g. `jnotes`), because it
   becomes part of the issuer URL.
3. **Provider type:** choose **OAuth2/OpenID Provider**, then set:
   - **Client type:** `Confidential`
   - **Redirect URIs/Origins:** add one entry with matching mode `Strict`:
     `https://notes.example.com/signin-oidc` (your public JNotes URL plus `/signin-oidc`). It must match
     exactly, including `http`/`https` and any port.
   - **Signing Key:** select a key (e.g. `authentik Self-signed Certificate`).
   - **Scopes:** leave the defaults (`openid`, `email`, `profile`).
   - **Subject mode:** leave the default (*Based on the User's hashed ID*). The subject is stored on the JNotes
     account at first sign-in, so don't change it afterwards or linked users won't be recognised.
4. Finish the wizard, then open the new provider and copy its **Client ID** and **Client Secret**.
5. Restrict who may sign in through the application's **Policy / Group / User Bindings** tab if you don't want
   every Authentik user to be able to authenticate to JNotes (they still need a JNotes account either way).

**Logout:** there is nothing to configure. JNotes' **Sign out** only ends the JNotes session (it clears
JNotes' own cookie and returns to `/login`); it does not call Authentik's end-session endpoint, so the user stays
signed in to Authentik and the next "Sign in with …" click signs them straight back in. If your Authentik
version asks for a post-logout redirect URI, you can leave it empty.

### 2. Configure JNotes

Set the three required variables (see [Configuration](configuration.md)):

```env
OIDC_AUTHORITY=https://authentik.example.com/application/o/jnotes/
OIDC_CLIENT_ID=<client id from the provider>
OIDC_CLIENT_SECRET=<client secret from the provider>
OIDC_DISPLAY_NAME=Authentik
```

- `OIDC_AUTHORITY` is the provider's **OpenID Configuration Issuer** (shown on the provider page) with the
  trailing slash: `https://<authentik-host>/application/o/<application-slug>/`. Authentik validates the issuer
  strictly, so a missing slash or the wrong slug fails with a discovery or issuer-mismatch error.
- `OIDC_DISPLAY_NAME` is the label on the "Sign in with …" button.
- With Docker Compose, put the values in your `.env` file and pass them to the `jnotes` service. The
  project's [`docker-compose.yml`](../docker-compose.yml) has the `OIDC_*` lines ready to uncomment;
  [`setup/docker-compose.example.yml`](../setup/docker-compose.example.yml) doesn't, so copy them into its `environment:` list.
  Then recreate the container (`docker compose up -d`). See [Running with Docker](docker.md).
- **Behind a reverse proxy that terminates TLS** (the usual setup), also set
  `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` (in `.env` with Docker Compose; see
  [Behind a reverse proxy](docker.md#behind-a-reverse-proxy-https), which applies without OIDC too). Without it JNotes only sees plain HTTP from the proxy, sends
  `redirect_uri=http://…/signin-oidc`, and Authentik rejects the login with a redirect URI error. The proxy must
  forward `X-Forwarded-Proto` and the original `Host` header (most do by default; a hand-written nginx config needs
  `proxy_set_header X-Forwarded-Proto $scheme;` and `proxy_set_header Host $host;`).

### 3. Create the matching JNotes users

JNotes never creates accounts from OIDC. For each person, an admin adds the user under
**Administration** with an **email that exactly matches the email on their Authentik user**. The first
sign-in through Authentik links the two. After that the link uses Authentik's stable subject id, so a later
email change in Authentik doesn't break sign-in.

An Authentik user with no email falls back to their `preferred_username` claim for matching, but setting an
email on the Authentik user is the reliable route.

### Troubleshooting

- **"Redirect URI mismatch" from Authentik:** the redirect URI in the provider must equal
  `https://<your JNotes URL>/signin-oidc` exactly. Look at the `redirect_uri=` parameter in the failing
  `/application/o/authorize/` URL: if it starts with `http%3A`, JNotes doesn't know it's behind HTTPS, so set
  `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` as described in step 2 and recreate the container.
- **Back on the login page with a "no account" message:** there is no unlinked JNotes account whose email matches
  the Authentik user's, or the account is already linked to a different subject.
- **Startup or sign-in fails fetching the discovery document:** the JNotes container must be able to reach
  `OIDC_AUTHORITY` over the network (DNS and TLS trust included, so a self-signed Authentik certificate needs to
  be trusted by the container).
- **No "Sign in with …" button:** all three of `OIDC_AUTHORITY`, `OIDC_CLIENT_ID` and `OIDC_CLIENT_SECRET` must be
  set and non-blank.
