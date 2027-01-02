# The core

Status: exploratory. The walking skeleton is being built.

Last updated: 2026 11 13

The platform's infrastructure: the thing every feature is reached through, and where nothing
interesting lives. The platform wide thinking that places it is in
`High-level/docs/platform-architecture.md`.

This is the most fully specified part of the documentation, which is what you would expect of the
part that gets built first. What is still open is noted where it sits rather than collected into a
list.

---

## What the core owns

- **Authentication**, and the account record.
- **Identity at the account level.** The core owns who you are as an account, the brain owns who
  you are as a person.
- **Routing** to features, which is a reverse proxy, Caddy, configured by a file rather than code.
  It also puts everything behind one domain, which is what makes cookies and requests between the
  core and features simple. See routing below.
- **The feature registry**, meaning the list of what features exist, where they live, and what
  they offer.
- **Its own frontend**, meaning the login pages and the front page, and what the shared navigation
  lists, through `GET /api/nav`. The bar itself is not the core's: it lives in `design/` and the
  proxy serves it, see "Navigation" in `High-level/docs/platform-architecture.md`.
- **Composing the front page**, meaning calling the display endpoints of whichever features you
  chose and assembling the result.
- **The public keys** that everything else verifies tokens with, served as a set at an
  endpoint.

## What the core grows into, and what stays out

The core changes as features arrive, and that is the workflow rather than a smell. Adding a
feature means three things outside the feature itself: a proxy entry, connecting it to the brain,
and deciding whether anything of it belongs on the front page, which means writing that feature's
piece of the page if it does. There is no rule against the core
changing, and there is no requirement that it never be down. Sessions survive a restart, since
tokens are verified locally rather than by calling back.

Two things still do not belong in it, for their own reasons rather than because a test says so.

**Domain data.** A general backend slowly absorbs every feature's data because it is always the
path of least resistance. Features own their data, the brain owns what it means, and the core
holds neither. Note that composing the front page does not breach this: a feature sends display
data for that moment, the core renders it and keeps nothing.

**Notification delivery.** It needs persistence and background scheduling, which is a different
runtime shape from a service that answers requests. Its own small service, see
`High-level/docs/platform-architecture.md`.

`projects` was considered for the core codebase and dropped, since it is simply a feature, and 
features stay out of core, if there are a lot smaller features that don't really deserve it's 
own feature we rather group them in a some kind of general feature later.

---

## Authentication

The core implements its own rather than adopting an identity provider or an off the shelf
framework. This is chosen with the tradeoff understood and it is not the general recommendation.
The usual advice against writing your own auth exists for multi tenant systems holding other
people's data at scale. Here the blast radius is a personal platform with a handful of invited
accounts, and the learning is a stated goal of the project rather than a side effect.

**The line while doing it: build the flows, never the primitives.** Registration, login,
sessions, token issuance and verification, refresh rotation, logout and password reset are
written by hand. Hashing, signing and randomness are library calls, always. Hand written crypto
is where hand written auth actually gets broken, and that part is firm.

**Registration is open but invite coded.** A single use code generated from a terminal command,
consumed by exactly one registration, and expiring. That keeps signup a real flow worth building
rather than a hardcoded bootstrap account, without leaving the platform open.

**An escape hatch, kept deliberately.** Token issuance and token verification stay behind
separate interfaces, and everything downstream only ever verifies, so an identity provider can
be dropped in later without touching the brain or any feature.

### The session

**Every service verifies for itself.** The core issues tokens and everything else verifies them
locally, with no call back to the core. Features and the brain read the user identity out of the
token and check the signature themselves. Nothing trusts a user id set by something upstream, and
the obligation that puts on a feature is in `High-level/docs/feature-contract.md`.

The alternative was verifying once at the edge and handing features a user id in a header. It was
dropped for two reasons. Routing is a config file doing path matching, so it cannot check a
signature, which means edge verification would need either a forward auth hook calling the core on
every request or every request routed through the core process, and the second makes the core a
hard dependency for every page load in the platform. That contradicts the tradeoff already
accepted for the nav, where the core being down costs a nav bar and nothing else. The other reason
is that a feature which believes a header holds no authentication logic at all, which is identity
arriving as a parameter wearing a different hat.

**The signing key is asymmetric**, an Ed25519 signed JWT. The core holds the private half and is
the only thing that can mint a token. Everyone else holds the public half and can only check one.
With a shared secret every verifier is also a minter, so any feature could issue a token for any
account, which is a strange property in a platform whose whole shape is features not trusting each
other. The core serves its public keys at an endpoint, so nothing hardcodes one or passes it around by
hand, and rotation stays a core only operation. RS256 is the fallback if a language picked
for some later feature has no Ed25519. PASETO was the alternative and lost on library coverage,
since most of the safety it adds is already bought by never hand writing primitives.

**The token carries a token id and a session id, and only changing a password reads one.** They
are there so a revocation mechanism can be added later without changing the format. Adding a claim
afterwards means updating every verifier and reissuing every live session; a claim that has always
been there simply starts being read one day.

**The session id is the family id**, not the id of the refresh token row. Rotation writes a new row
every thirty minutes, while the family lasts the whole session, and a family is what gets revoked:
by logout, reuse detection, a reset, or a password change. Changing a password is the first thing
to read the claim, since it revokes every other session but keeps the current one, and the refresh
cookie that could identify the current one never reaches that page.

**The session lives in two cookies.** The access token on `Path=/`, so it reaches the core and
every feature. The refresh token on `Path=/auth`, which holds refresh and logout and nothing else,
so it never reaches a feature at all. Logout is there rather than beside the other pages because it
revokes the family the refresh token belongs to, and so has to receive it, whether or not the access
token is still valid. It finds the family by the hash of that token whatever state its row is in,
since a used or expired row still names its family, and its GET is a page with a button that posts
it, since state never changes on a GET. Both `HttpOnly`, `Secure`, `SameSite=Lax`. They are
`__Host-access` and `__Secure-refresh`, and the prefixes make the browser enforce the attributes
rather than trusting whoever set them: `__Host-` requires `Secure`, `Path=/` and no `Domain`, and
`__Secure-` requires `Secure`. `__Host-` cannot be used on `Path=/auth`, so the refresh cookie
takes the weaker one.

Cookies rather than a token held in JavaScript, because with everything on one origin the browser
attaches the session by itself, so a feature frontend needs no code to be authenticated, and
`HttpOnly` means a script that gets onto a page cannot read the token. A bearer token in
JavaScript is immune to CSRF but is lost outright to any XSS. CSRF is close to fully solvable and
token theft through XSS is not, which is the whole trade.

**CSRF is handled by `SameSite=Lax`, an `Origin` check on anything that changes state, and never
changing state on a GET.** No synchronizer tokens and no double submit, so there is no shared
state between the core and features. Accepting only JSON on mutations called by `fetch` closes the
same hole a second time and costs nothing. The core's own pages are the exception: login,
registration and the refresh page post plain forms, see the core's frontend below, and rely on
`SameSite` and the `Origin` check alone, which behave the same for a form as for a `fetch`.

**The refresh token is opaque rather than a JWT.** A random string, stored hashed, usable once. Each
refresh mints a new one and marks the old one used. Presenting an already used token means a copy
exists somewhere, so the whole session family is revoked and that person logs in again. The answer
is the one a dead token gets, both cookies cleared and a redirect to login, and the core logs one
warning naming the account and the family, never the token, which is the only trace a possible theft
leaves. A used token of a family already revoked is a plain login, since there is nothing left to
revoke and the theft was reported once already. This is also what makes logout mean something and
what lets sessions survive a restart, since the truth is a row rather than a signature.

Nothing about a session is deleted in normal operation. Rotation marks a row used, and logout,
reuse detection, a password change and a reset mark it revoked. The used row is what makes reuse
detectable, so a `DELETE` anywhere in these flows quietly turns a replay into an unknown token.

**Marking a token used is one conditional update**, setting the used time only where it is still
empty and returning the row. Read first and write second, and two concurrent refreshes both find the
token unused and both rotate it, so the family forks and nothing ever notices. The request whose
update changes nothing has lost that race, so it reads the row again and decides again, which gives
it the grace below, or a login if the family was revoked while it waited. Invite codes and reset
tokens are consumed the same way, for the same reason: two registrations racing on one code would
otherwise both succeed, and a single use code would make two accounts.

**Rotating and revoking take the family's lock first**, a transaction scoped advisory lock keyed by
the family id, since there is no row per family to lock. The conditional update keeps two rotations
apart, but not a rotation and a revoke: under READ COMMITTED a revoke that waits on the row a
refresh is marking then sees that row and not the one the refresh inserts, so a logout would report
success while the other tab's new token stays live. With the lock, whichever comes second waits, and
reuse detection revokes under it exactly as logout does; a revoke then sees the new row, and a
rotation then finds its token revoked. Revoking a whole account, as a reset does, takes the lock of
each of its families, in family id order, before the statement that revokes them. The key space is
shared with sqlx's migrator, which holds a session advisory lock keyed from the database name while
`migrate` runs, so a family whose key collides with it would wait out a migration, nothing worse.

**A token used within the last thirty seconds is not reuse.** The window is inclusive: a token used
at most thirty seconds before the request is grace, one second later is reuse, and the used check
comes before the expiry checks, so a replay is caught however old the token is. Normal browsing
presents the same refresh token twice: two tabs reloaded after a break, or one page whose API calls
all get a 401 at once. Without a grace window the second of them revokes the family, and using the
platform logs you out. Inside the window the late request gets a fresh access token and nothing
else, no rotation and no new refresh cookie, because tabs share one cookie jar and whichever request
won has already set it. That keeps the outcome independent of which response arrives first. The cost
is that a stolen copy presented within thirty seconds of the owner's own use earns one access token
without being caught then. It cannot mint anything further, and if the thief got there first, the
owner's next refresh falls outside the window and revokes the family, so detection is delayed rather
than lost. An inactive account gets no grace, since grace issues an access token, but a replay
outside the window still revokes and is logged whatever the account's state.

**The access token lasts thirty minutes, and that number is the revocation window.** A locally
verified token cannot be called back on, so a logout or a stolen laptop stays live until it
expires. The refresh token dies the instant you act, so nothing new can be minted, and the worst
case is one already issued access token surviving half an hour. Fifteen minutes is the textbook
figure and is aimed at a stranger replaying a stolen token, which is not the threat on a platform
with a handful of invited accounts.

**An agent's token is an access token with a level, and lasts five minutes.** An agent holds a key
of its own and exchanges it at the core for an access token signed like any other, carrying `lvl`,
its level, `read`, `change` or `everything`, and `akid`, the key's id, and no `sid`, since it
belongs to no browser session; a token with `lvl` is an agent's, one without it a user's. Its
claims, the levels and how a route names the one it requires are in "A third way, an agent's token"
in `High-level/docs/feature-contract.md`, and the fixture is `agent-token.jwt` in
`contracts/token/`. Five minutes rather than thirty because the key, not the token, is what the
owner takes away: no refresh token stands behind an agent token, a new one is exchanged for the key
each time, so a key taken away works for at most five more minutes, through the last token
exchanged. The verifier, `src/claims.rs` and `src/verifier.rs`, reads both kinds, and refuses a
level it does not know and a token mixing the two, where it used to ignore a claim it did not know:
a verifier that ignores `lvl` would read an agent token as the owner's full token, which is why
every verifier learns agent tokens before the core issues one. The core's own routes are closed to
them: none names a level, and `src/session.rs`, the one check behind every core page and API, takes
only a user's token from the access cookie, so an agent token is answered as no token, in the
cookie or in an `Authorization` header, which no page or API of the core reads.

**The clock leeway on verification is chosen, not inherited, and it is five seconds everywhere.**
JWT libraries accept a token slightly past its expiry to absorb clock skew, and their defaults
differ: Rust's `jsonwebtoken` allows sixty seconds unless told otherwise, PyJWT none. Left at the
defaults, the core and a feature disagree about when the same token died, and the thirty minute
window above is quietly thirty one. Every verifier, the core included, sets the leeway explicitly
to the same value. Five seconds is small enough to leave the window meaning what it says and large
enough that services on different machines one day do not reject a fresh token over a clock
drifting by a second. The core goes one step further and turns `jsonwebtoken`'s expiry check off
altogether, since it reads the system clock and cannot be handed a time: the library checks the
algorithm, the signature, the key id and that the claims are there, and the core checks
`exp + 5 >= now` itself, with `now` a parameter, so the boundary is tested to the second and the
sixty second default cannot apply even by accident. The boundary is exact and part of the contract:
`now` is whole seconds since the epoch, rounded down, and a token is still accepted at `exp + 5`.
Libraries differ here too, PyJWT refusing at `exp + 5`, so a verifier in another language turns
its library's expiry check off and makes the same integer comparison against a time passed in.

**The refresh token lasts fourteen days idle, and the session thirty days in total.** Each refresh
issues a token expiring fourteen days out, or at the family's thirty day cap if that comes first,
and rotation never moves the cap. The idle limit ends a session left alone. The cap is for the case
reuse detection cannot see: a copy is only caught when both copies get used, so a stolen laptop
whose owner simply logs in somewhere else leaves the stolen family alive for as long as the thief
keeps refreshing it. Changing the password revokes it, but only if the owner thinks to. The cap
is the backstop for when they do not, and costs one login per device a month. The refresh
cookie's lifetime matches the token's, so the browser drops it when the core would reject it
anyway.

**Expiry is not free for features.** An API call gets a 401 and the frontend refreshes and
retries, but a plain page load needs the feature's backend to redirect to the core and back. So a
feature holds signature verification and one redirect, which is little but is not nothing.

**The refresh endpoint is the one place that decides between refreshing and logging in.** A feature
sends every request without a valid access token there, whatever the reason, see
`High-level/docs/feature-contract.md`. A valid refresh cookie gets a rotation, both cookies set, and
a redirect back, and one used within the grace window gets the access cookie alone. Anything else
goes to the login page carrying the same return path, and login sends you there afterwards. A
refresh also checks that the account is still active, so disabling an account ends its sessions at
their next refresh rather than up to thirty days later. That check comes last, after the checks on
the token itself, so that reuse detection sees a replayed token whatever the account's state. The
access cookie's lifetime matches its token, thirty minutes, and logout clears both cookies as well
as revoking the family.

**Refresh is always a POST.** A redirect arrives as a GET, and state never changes on a GET, since
that rule is what makes `SameSite=Lax` enough. So the GET on the refresh endpoint only renders a
small page whose form posts to the same path at once, with one line of inline script and a visible
button if scripts are off. A GET without a refresh cookie has nothing to refresh, so it goes
straight to the login page with the return path, and an anonymous visitor never sees the refresh
page. The POST passes the same `Origin` check as everything else, and it is the same request a
frontend's `fetch` makes after a 401, so refresh has one behaviour however it is reached. It answers
303, back with both cookies set, back with the access cookie alone inside the grace window, or to
login with both cleared, and a server error is the one other answer: 500, with the cookies left
alone, since an outage is not a dead session and clearing them would log everyone out over a blip.
It costs a round trip at most once every thirty minutes. Keeping refresh as a GET would have been
defensible, since a forced refresh only rotates your tokens inside your own browser, but a rule with
one justified exception is how the next one arrives.

**A return path is only ever a relative path**, starting with a single `/`. An absolute URL or one
starting with `//` is dropped and replaced with the front page. Without that, the login page is an
open redirect: a genuine login link that lands you on someone else's site afterwards. It travels as
the query parameter `return_to`, in the core and in every feature, and is checked once, after
decoding. A backslash, a control character or whitespace anywhere refuses it too, and so does more
than 2048 bytes, since browsers read `\` as `/` and drop tabs and newlines, which turns `/\evil`
and `/<tab>/evil` into `//evil`.

### Agent keys

**An agent key is exchanged at `POST /auth/agent-token`, and only while it lives.** The key is
`pak_` and thirty two random bytes from the source refresh tokens come from, `src/secret_token.rs`,
handed to the owner once when it is made and stored only as its hash, like the core's other
secrets, see the core's data below; the prefix says what a key is when one turns up in a log or a
paste, as Dev flow's `dfw_` worker keys do. The agent sends it in `Authorization: Bearer` with
nothing in the body, and gets `{"access_token": "...", "expires_in": 300}`, a token from
`Issuer::issue_agent` whose `sub` is the key's account, `akid` the key's id and `lvl` its level.
The key is read from that header and nowhere else: a key in the body, the query or a cookie is no
key, so it is never written into a URL a log keeps. It exchanges while it is not taken away, its
account is active, it was used within ninety days, or made within ninety days if it never was, and
it was made less than a year ago, 365 days, however often it is used; each limit is the first
instant it no longer works, `agent_keys::exchangeable` in `src/agent_keys.rs`. So a key forgotten
somewhere dies by itself, and none lives forever. A disabled account's keys stop with it, as its
sessions do at their next refresh. Every refusal is the same 401, `WWW-Authenticate: Bearer` and
no body, so whoever holds a guess cannot tell a key taken away, or expired, from one that never
existed. An exchange writes the key's last use, which the owner's page shows; with a five minute
token that is at most a write every five minutes per agent. The write is a conditional update
that changes nothing once the key has been taken away, and the token is issued only after it, so
taking a key away takes effect at once for the exchange; a token already issued lives out its five
minutes, the accepted window above. The route is the one route outside the `Origin` check, merged
after it in `app` in `src/lib.rs`: it takes a key from a header no browser sends by itself and
never reads a cookie, so a page on another origin cannot make a browser exchange anything, the
reasoning behind Dev flow's worker routes. Nothing limits the rate of exchanges beyond what the
core already has: a key is thirty two random bytes, which cannot be guessed however fast.

**The owner makes and takes away keys on `/settings/agents`.** The page, `src/agent_keys_page.rs`
and `templates/agent_keys.html`, reached from "Agent keys" on `/settings`, is built like
`/settings/password`: it needs a user's session, so an agent token never opens it, and it changes
state only by a `POST` behind the `Origin` check. It lists the account's keys that were not taken
away, each with its name, level, when it was made and when it was last used, "never used" until
then. Making a key takes a name, a level and the current password, verified as changing the
password verifies it, and a refused form comes back empty. The key is shown on the answer to the
making and never again, since only its hash is kept: that answer is a `200` with
`Cache-Control: no-store`, not a redirect, as there is nowhere to redirect the key to. The same
answer shows, under the key, the one line that connects Claude Code with it, `claude mcp remove
platform --scope user 2>/dev/null; claude mcp add --transport http --scope user platform
<origin>/mcp --header "Authorization: Bearer <key>"`, at the core's public origin, which `app`
hands the page, with a Copy button: it holds the key, so it too is shown there only. The key alone
stays above it, for any other client. Taking a key

away asks for no password and posts to `/settings/agents/{id}/take-away`, scoped by the account.
The page says that `everything` is only for a chat the owner sits in himself, that a copied key
works until it is taken away, and that a token already exchanged lives at most five more minutes.

### The signing key

The private key signs every token in the platform. If it leaks, anyone can mint a token for any
account and everything above is void, so it is handled differently from other configuration.

**It never goes in the repository, not even in development.** A development key committed for now
is how a production key ends up committed later, because the file already exists and someone fills
it in. Configuration arrives as environment variables, loaded from a file that is not tracked,
with a tracked example listing the names and no values.

A fixed seed inside the core's test code is not an exception to this. The token contract test
signs with one so the output is the same bytes every time, see contract fixtures in
`High-level/docs/platform-architecture.md`, but it is a constant in a test rather than a key file,
the core never loads a key from anywhere but the environment, and nothing it signs verifies against
a real key set.

**Every environment generates its own**, from a small command in the core that emits a keypair. A
development key must never verify anything real. `platform_core keygen` prints
`CORE_SIGNING_KEY=<seed>` for the untracked `.env`, the private key as its 32 byte Ed25519 seed in
base64url without padding, the same encoding as the secret tokens, with the key id on stderr. The
public key and the key id are derived from the seed at startup, never configured, and the core
refuses to start without a valid key rather than generating one, which would log everyone out on
every restart.

**The token header carries a key id, and the endpoint serves a set rather than one key.** Both are
unused while there is a single key. They are what makes rotation possible later without a flag
day: publish the new key, start signing with it, keep verifying the old one until everything signed
with it has expired, then drop it. Without them, rotating means every live token becoming invalid
at once and every verifier being restarted in the right order. This is the same trade as the token
id above, free now and expensive to retrofit.

**The set is served at `GET /.well-known/jwks.json`**, public and without a session, as a JWK set
(RFC 7517, with the Ed25519 key type of RFC 8037): `{"keys":[...]}`, one entry per key the
verifier trusts, each with `kty` `OKP`, `crv` `Ed25519`, `alg` `EdDSA`, `use` `sig`, the key id
as `kid`, and the public key as `x`, in base64url without padding. It carries no cache headers: a
feature caches the set in its own process, by the rule in `High-level/docs/feature-contract.md`.
`contracts/token/jwks.json` holds the body as it is served for the contract fixture's key.

**No pepper on the password hash.** It adds a second secret to protect in exchange for very little
on top of Argon2id.

### Password reset, and changing a password

Reset works like registration: a command generates a single use token and no email is involved.
`platform_core reset <email>` trims and lowercases the email, prints the token alone on stdout and
its expiry on stderr, as `invite` does, and fails with `no account with that email` when there is
none. You paste the token into the reset page, `/reset`, and set a new password. Delivery is the
only missing piece, and delivery is exactly the piece that belongs to the notification service, so
when that exists the flow does not change. The core sends a delivery request instead of printing.

Sending mail from the core is ruled out rather than deferred. It is the drift the notification
decision exists to prevent, and it would pull a provider, deliverability and templates into a
service holding one account.

**Consuming a reset token revokes every session for that account.** A reset happens because someone
may have the password, so a session that survives it defeats the whole point. Consuming the token,
setting the password and revoking the sessions are one transaction, with the password checked and
hashed before it begins, so a token is never spent without the password changing. This is also where
the thirty minute window is least comfortable: nothing new can be minted, but an access token
already in someone's hands keeps working until it expires. It does not change the answer at this
size, since an attacker would have to be inside the account during that particular half hour, but it
is the scenario that comes closest to justifying the revocation feed under what we are not doing.
One gap is left open: a login with the old password that commits while the reset runs can leave one
live session. It needs the old password and a window of milliseconds, and closing it means an
account level lock in login.

**The token is short lived, an hour rather than a day**, stored hashed, usable once. That is the
invite code machinery again rather than anything new. Using it does not log you in: it sets the
password and sends you to the login page, because letting a reset token turn into a session adds a
second path by which something becomes a session, and that is a category worth keeping to exactly
one.

**Changing a password while logged in is a separate flow.** It requires the current password, and
it revokes your other sessions but not the one you are sitting in. It is also the one you will
actually use. It is the page `/settings/password`, reached from "Change password" on `/settings`, and like any
core page it needs a valid access token. The family it keeps is the one named by that token's `sid`
claim, since the refresh cookie lives on `Path=/auth` and never reaches the page. The current
password is verified and the new one checked and hashed before a transaction that sets the password
and revokes every other family of the account, so one never happens without the other. A wrong
current password and an account that is not active get the same answer, after the hash has been
verified, as at login, and the form never renders a password back. Success lands on
`/settings/password?changed=1`, which says so, so a reload cannot post the form again. The other
sessions' access tokens keep working until they expire, at most thirty minutes; what ends at once
is their ability to refresh.

**No defence against user enumeration, deliberately.** A public forgot password form has to answer
identically whether or not an address exists, or it becomes a way to find out who has an account.
There is no such form here and the command is run by the owner, so the concern does not arise.
Worth writing down, because it is a reflex that would otherwise be carried forever without anyone
remembering the reason.

This is about reset only. Login is a public form, so it does the cheap thing: the same answer for an
unknown email and a wrong password, and an Argon2id verification against a dummy hash when the
email is unknown, so the timing does not tell them apart either. A disabled account gets the same
answer too, after its real hash has been verified, so it costs the same. The dummy hash is made at
startup with the same parameters as every real one, so the timing still matches if they change.

Registration is a public form too, and it checks the invite code before the email. A bad, used or
expired code all get the same answer, and only once the code has been consumed does a taken email
get its own message, rolling the code back unused. So only someone holding a valid code can learn
that an address has an account, and holding one is exactly the trust registration grants.

---

## The core's data

Five tables, and nothing else.

`accounts` holds the id, the email, the password hash, a status, and when it was created.
`invite_codes` holds the code hashed, when it was created, when it expires, when it was used and
by which account. `sessions` is the refresh side of the token model: id, account id, family id,
token hash, issued at, expires at, family expires at, used at, revoked at. The family expiry is set
at login and copied forward on each rotation, so a refresh can respect the cap by reading one row.
`password_reset_tokens` has the invite code shape with the account id in place of `used_by`: token
hash, account id, created at, expires at, used at. A reset token belongs to an account from the
start, since reset is the invite code machinery again, see password reset above. `agent_keys`
holds the keys agents exchange for a token: id, the token's `akid`, account id, the name the owner
gave it, its level, the key hash, when it was made, when it was last used, and when it was taken
away, null while it lives. Taking a key away sets that time and deletes nothing, so a key taken
away stays to show it was, see the exchange above.

Invite codes, reset tokens, refresh tokens and agent keys are stored hashed. Each of them is a
credential, and a database backup should not be a working set of them. All four are plain random
bytes rather than UUIDs, since a UUIDv7 carries its own creation time and a secret should carry
nothing.

They are hashed with SHA-256, not Argon2id. A slow hash exists to make guessing expensive, which
matters for a password a person chose and not for thirty two random bytes, which cannot be guessed
either way. And each of these is found by its hash, so the hash has to be deterministic and cheap,
where a salted slow hash would mean no index to look it up by.

Passwords are hashed with Argon2id through a library, per the line above about primitives.

**A password is 15 to 1024 characters, and nothing else is asked of it.** Fifteen is NIST SP
800-63B's minimum for a password that is the only factor. The upper bound is far above its "allow
at least 64" and exists only so the input is bounded. No composition rules, which NIST advises
against, and a password is never trimmed or truncated. Three things are left out deliberately. No
Unicode normalisation, which NIST recommends: it adds a dependency, and passwords here come from a
password manager. No blocklist of breached passwords, which NIST requires: fifteen characters
already excludes almost every entry on the common lists, the accounts are a handful of invited
people, and the standard check is a call to a third party during registration. And no rehashing
when the Argon2id parameters rise, since the stored string carries its own and old ones still
verify. Each is worth revisiting if the platform ever has accounts it did not invite.

Email is normalised to lowercase and unique on that. Treating two spellings of one address as two
accounts is a bug that first appears on a phone keyboard that capitalises.

Nothing records a user agent or an IP address on a session yet. That would be wanted the day
there is a device list to render, and adding a column to a table with three rows in it costs
nothing, which is exactly what the next section is not.

### The user id

The account id is a UUIDv7, minted by the core and by nothing else.

It is the hardest value in the platform to change, and that is worth understanding rather than
taking on faith. It is not stored in one place. It is copied into the brain's events and claims,
into every feature's own tables, and into every token in flight, across databases that cannot be
joined and are never migrated together. Any other column is one `ALTER TABLE` away from being
different. This one has no migration at all, because no service holds both the old value and the
new one, and the brain's event log is append only, so rewriting an id in it contradicts the thing
the log is for.

**Not a counter.** Sequential integers are fine inside one database and dangerous the moment the
value leaves it. Account five in a development database is a different person from account five in
production, so restoring a partial backup, seeding a test environment, or importing anything from
v1 can attach one person's history to another account with no error raised. The whole isolation
story rests on this value being right, so it should be impossible to confuse rather than merely
unlikely.

**Not the email either.** A key should identify and nothing more. Email changes, and then either
every copy gets rewritten or the key quietly lies. It also copies personal data into every table
in every service, which is a strange thing to do deliberately in a system built on isolation.

**Version 7 rather than 4**, for index locality. A random key lands in a random page of a B tree
on every insert, so pages split half full and the working set becomes the whole index instead of
its hot end. A time ordered key lands at the right hand edge like a counter does. Nobody notices
this on a small table, and the brain's event table is append only and grows forever, which is the
one place it bites. The cost of v7 is that it leaks its own creation time, which is meaningless
for an account and is why secrets are not UUIDs.

**An identity provider maps to this id rather than replacing it.** If the escape hatch above is
ever used, the provider arrives with its own subject identifier, and in the moment it will look
simpler to let that become the user id. It is not: an external id reaching the brain means
rewriting the append only log. The core translates at the edge, and everything downstream keeps
storing what it was handed without interpreting it.

### Row level security does not apply here

The platform enforces user isolation in the datastore rather than in query discipline, and
`High-level/docs/platform-architecture.md` has the reasoning and the four conditions that make it
real. The core is outside that rule.

Look at what its queries are. Login finds an account by email, run by someone who has not yet
proved they are anyone. Refresh finds a session by its token hash, located by the secret rather
than by its owner. Redeeming an invite code is the same shape, and so is exchanging an agent
key. There is no user id to put in the transaction scoped setting at the moment any of them run,
because producing that user id is the entire job. Switching policies on would make login return
zero rows, so it would have to be carved back out with an unauthenticated role permitting exactly
those reads, which is ceremony protecting nothing.

The deeper reason is that row level security earns its cost where the query surface is large,
growing and written over years, which is the brain exactly. The core is a fixed handful of queries
in one small codebase, and most of them cannot be user scoped even in principle. A safety
mechanism placed where the failure mode is not becomes decoration.

Where a query can be user scoped, it is, in the query itself. Listing an account's agent keys and
taking one away name the account in the `WHERE` clause beside the key's id, `src/agent_keys.rs`,
so one account can never see or take away another's key even with its id in hand, and a key
exchanges only for the account it belongs to.

Two halves of the discipline are kept anyway, because they cost nothing and stand on their own:
the application connects as a role that does not own its tables, and migrations run as the owner.

**The running core holds only the app role's connection string.** The owner's is never in the
core's environment file, because the binary loads that file on every run, the server's included,
and a core holding the owner's credentials has the role split only on paper. The `migrate`
subcommand reads the owner's connection string from a variable of its own, set in the terminal for
that one command. sqlx's query macros are pointed at the app's variable, so they check queries as
the app role.

The tests hold a third, the Postgres superuser's, in `CORE_TEST_ADMIN_DATABASE_URL`, used only to
create a database per test from a migrated template. It follows the owner's rule: never in the
environment file, set in the terminal or on the one CI step that runs the tests. Each test still
connects to its database as the app role, so it tests what the running core is, see
`Core/tests/common/mod.rs`.

**The application role is granted no `DELETE`.** Nothing in the core deletes in normal operation,
see the session above, and a `DELETE` that slipped into a session flow would turn a replay into an
unknown token without raising anything. Without the grant it is a permission error instead.
`TRUNCATE` is withheld too, since it empties a table without needing `DELETE`. The day something
genuinely needs deleting, account deletion or pruning old sessions, it gets a grant in a migration
of its own.

---

## Routing

Caddy, configured by a Caddyfile that sits next to the feature registry and changes in the same
commit.

Chosen over Traefik because what Traefik is built for is not what this is. Its strength is
discovering routes from whatever is running, through Docker labels or Kubernetes, and here the
services run natively and the registry is static by decision, so it would be used through its file
provider, which is the Caddyfile in more YAML. The local certificate authority that
`High-level/docs/platform-architecture.md` asks for is built into Caddy and would be a second tool
alongside Traefik. nginx has neither. Worth revisiting if the platform ever moves to containers
that come and go, and cheap to be wrong about, since the proxy is a handful of routes in one file.
Trusting Caddy's local root on the laptop is a manual step, done once.

Two rules come with it.

**The proxy is for browsers, and services call each other directly.** The core calls a display
endpoint at the upstream address in the registry, and a feature fetches the public keys from the
core's own address, given to it as configuration. Going through the proxy would mean every client
library trusting Caddy's local root, and the day one forgot, it would surface as a TLS error in
some other language's HTTP client.

**The path prefix is kept, not stripped.** A feature receives `/canary/...` rather than `/...`, so
its links and redirects are right without it knowing a proxy exists. Nothing in a feature depends
on anything Caddy specific, which is what keeps changing proxies a config file rather than a
migration.

---

## The feature registry

A config file the core reads at startup, not a database table.

The deciding argument is that routing is already a config file for the proxy. If the registry were
a table, adding a feature would mean editing a file and inserting a row, and those two could
disagree about the same fact, which is a class of bug with no upside whatsoever. The two files sit
in the same directory and change in the same commit.

The rest follows. The registry holds no user data and has no user scope, so it would be a strange
guest in a database that is otherwise entirely per account. Nothing edits it while the system is
running, since there is no interface for registering a feature and there is not going to be one.
And a table quietly invites a registration endpoint, which invites features announcing themselves
at boot, which is a distributed systems problem that does not otherwise exist here.

Four fields per feature are enough to build against: display name, path prefix, upstream address,
and the display endpoint if it has one. A fifth, optional, names the feature's icon in the menu, a
sixth, optional, its attention endpoint, which the nav bar asks for the dot on the feature's row,
a seventh, optional, its pages, which the menu lists under it, and an eighth, optional, whether
the menu lists it at all. The fuller manifest, a read API version, the entity types
a feature exposes, the scopes it requests, has no consumer yet. It belongs to the brain and to a
platform with several features, and writing it before either exists would be guessing.

The file is `infra/features.toml`, one `[[feature]]` table per feature in the order the menu lists
them and Home asks them, Dev flow, Review and Canary today, of which Home asks Dev flow and Review,
since Canary has no `display`, and the menu lists the same two, since Canary's `menu` is false,
with the keys `name`, `prefix`,
`upstream` and the optional `display`, `icon`, `attention`, `sections` and `menu`. The comment at its top
gives the rule for each; the core checks them, along with unique names and prefixes, and refuses
an unknown key, so a typo cannot silently drop a setting. The core reads the file from
`CORE_FEATURE_REGISTRY`, which is unset everywhere today and then means `../infra/features.toml`,
relative to `Core/`, where the core runs. A file it cannot read or parse stops it at startup with
the path and the reason rather than starting without its features, and it prints the features it
found. The core checks only the shape of `icon`, lowercase letters, digits and hyphens, and passes it
in `/api/nav`: which icons exist is the design's, in `design/nav.js`, so the core never learns
their names. `attention`, like `display`, must be a path under the feature's own prefix, and the
core passes it in `/api/nav` as `attention_url` and never calls it: the nav bar asks it from the
browser, see "The attention endpoint" in `High-level/docs/feature-contract.md`. `sections` is a
list of `{ name, path }`, each name not empty and each path the feature's prefix or a path under
it, which `/api/nav` passes as the feature's `sections`, left out when there are none; the
feature's frontend keeps the same list for its own pages, in its `sections.ts`. `menu`, true when
left out, is false for a feature reached another way, as Canary, a technical check, is from the
settings page: `/api/nav` leaves such a feature out. Canary names no `display` either, so Home
never asks it. The
rules and the loading are in `src/registry.rs`.

The cost is that adding or disabling a feature needs a restart, which is consistent with the core
changing as features arrive being the workflow rather than a smell.

---

## The core's frontend

The core renders its own HTML, from a template engine in Rust. No Node in the core, no build
step, no second process. The pages are the login and registration flows, the front page, and
whatever account screens arrive later.

**Why not a TypeScript application, when feature frontends are expected to be one.** Server
composition is the reason. An application cannot serve a composed page in one response: it loads
a shell, then asks, and the composition either moves into the browser or becomes a JSON endpoint
rendered after a second round trip. Rendering on the server is what the front page's whole design
rests on, so the core's frontend is the one place the platform's frontend language does not apply.
Feature frontends are unaffected.

Two things come with that and both are worth having on their own. Login is a plain form post, so
the most security sensitive surface in the platform works with no JavaScript at all and carries
the least code it can. And the `Origin` check that handles CSRF behaves identically for a form
post and a fetch, so there is one mechanism rather than two.

**The nav script is used on the core's own pages too**, rather than the nav being rendered into
the templates. The core has the feature list in hand and could render it directly, but then the
bar exists in two implementations and they drift. The base template includes it the way a feature
does, from `/design/nav.js`, with the design files beside it.

**The core serves no shared asset.** What every page shares, the tokens, the fonts, the page shell
with its page container, and the nav bar, is in `design/` and served by the proxy, see "The design
folder" in `infra/README.md`. Every core page links, in this order, `/design/tokens.css`,
`/design/fonts.css`, `/design/page.css`, then the core's own stylesheet, `/assets/core.css`, and
loads `/design/theme.js` in the head and `/design/nav.js` deferred. Its content sits in
`<main class="page">`, the page container `page.css` holds, which canary's page uses as well.

**The core's stylesheet builds on the shared values.** `/assets/core.css` holds only what is the
core's own, its forms and the front page's cards, and every colour in it, and every size that has a
token, is a `var(--…)` from `design/tokens.css`; it defines no variable of its own, so none can
shadow a token, and a test keeps raw colours out of it. The pages are not React, so they do not
use the component package in `design/ui/`: they follow the same written rules in section 4 of
`design/DESIGN.md` with plain classes. A form sits in a card, centred and at most 26rem wide, its
submit button is the primary button and any other button secondary. A refused form names the
field it is about, which is marked `aria-invalid` and shows the message under it, starting with
"Error". Home, `templates/front.html`, is the title "Home" and one line under it, how many things
need the person, "3 things need you." or "Nothing needs you right now.", then a row of two cards,
`.home-row`: "Needs you", wide, in the needs you outline while anything needs the person, and
"Review", narrow, one column on a phone; the Workers card under it; and last a row of what
happened, "Since yesterday", wide, and the week beside it, which stack on a phone too, with the
placeholder of any feature the core has no card for under them. Needs you lists at most three
things by name, each a row that links to its page under Dev flow's Needs you, its title, what it
is and where, and the one word on the right, then "Open the whole list"; with none, "Everything is
done. New things show up here and as a number in the menu." The lines for a stale picture, an
expired GitHub link and a Claude login that is due stand under it. Review says how many cards are
due and offers "Start review", the page's one primary, there and disabled with "Nothing due" and
when the next one comes otherwise. Workers says what every worker does, by project: its header the
sum, "2 working, 1 free, 1 on hold", then a box per project, wrapping, its name the link to its
board and "4 cards next" under it, and a row per worker, inset, its first line what it works on,
"No cards to take", what holds it or what is wrong, the line under it what is done to the card and
for how long, what waits for the person, or when the hold ends, "Starts by itself today 18:00",
and its status on the right: working in the running colours, free and on hold in the idle ones, a
problem in the failed ones, never amber, since a worker never needs the person. Several idle for
the same reason are one row, "2 workers". At most six boxes show, those with a problem first, then
those working, and "All projects" leads to the rest; with no project the card is left out. Each
row leads where it is acted on. "Since yesterday" lists at most five things Dev flow did since
midnight yesterday in the person's zone, newest first, each a row that links to its page, its time,
"07:40" today and "25 Dec" before, and what happened: "7 cards were merged in Find your way
around", one row per feature and day, "Find your way around is in main", "Find your way around was
approved" and "Show the habits list stopped". The week is seven bars, today last, its heading the
finding, "13 cards done in 7 days", each bar its number over it and its day's two letters under it,
in secondary text, never amber, drawn as plain elements as high as their share of the busiest
day's, with the day and the number in words for a screen reader, "Monday 21 Dec, 2 cards". With
nothing since yesterday the list is left out, with no card done in seven days the week is, and
the row with both; either alone takes the whole row. A feature that could not be shown is the empty state in its own
place, the rest of the page as it is. A card's first child is a `header` holding its title, an
`h2` in the label style rather than a link. The checks every page shares, in `e2e/look.py`, run on each
of these pages, see "The look checks" in `e2e/README.md`.

**The settings page, `/settings`,** is the account and the platform's own state on one page,
`src/settings_page.rs` and `templates/settings.html`, reached from Settings at the bottom of the
menu, its tab on a phone, and the only place that says who is logged in. It begins with a card of one row, "Notifications", "What the platform has told you", to
`/notifications`, the list of notifications, with how many are new: `<platform-unread>` from
`/design/nav.js`, which shows the number the menu asked the notification service for, so the core
never calls the service, and shows nothing when the menu has none. Then two cards in a row of
cards, Account and System, that stack on a phone. Account has the
email, then rows to `/settings/password`, to `/settings/agents`, the row "Notification settings",
"Choose what the platform tells you about", to `/notifications/settings`, the notification
service's page, see `notifications/README.md`, the theme button and to `/auth/logout`, each an inset row pressed whole; the theme button is `<platform-theme>` from
`/design/nav.js`, the code the menu's own button runs, so there is one implementation. System has
the backup line, from `templates/backup_line.html`, the one file the front page includes too, so
both say it the same way, the row "Release" to Settings › Release, see "The release page" below,
and "Login check (Canary)", a link to `/canary`: the page never calls Canary. Like every core page it needs a user's session and names no level, so an agent token never
opens it. `/settings/password` and `/settings/agents` carry `current="settings"`, so the menu marks
Settings on them, and start with the path PageHeader draws, "Settings / Change password" and
"Settings / Agent keys", Settings a link back, from `templates/settings_path.html` in the
`page-path` look of `design/page.css`, since these pages have no React. Every core page links the web app manifest and the
Home Screen icon from `templates/base.html`, so the platform can be added to a Home Screen from
Home, see "The design folder" in `infra/README.md`.

**Styling has no build step either**, just that stylesheet and the design files.

**Home has one small script, `/assets/home.js`**, served by the core from `assets/home.js` as the
stylesheet is, with its validator. Home is as fresh as its last load, so the script loads it anew
when the page becomes visible again more than a minute after it was drawn, and when the browser
brings it back from its cache by the back button after that long. It never reloads while the person
looks at it, so nothing moves under them, and it does nothing else: no framework, and the page
works without it.

**The Copy button has one too, `/assets/copy.js`**, served the same way from `assets/copy.js`, and
loaded only by the answer to making an agent key. A button with `data-copy` copies the text of the
element it names with `navigator.clipboard.writeText` and says "Copied"; where the browser refuses,
it says "Select and copy it", and the command stays selectable text in its `<pre>`. No inline
script, and the page works without it.

**The release dialogs have one, `/assets/release.js`**, served the same way, and loaded only by
Settings › Release when it offers a release. A button with `data-dialog` opens the dialog it
names with `showModal`; Cancel, Escape and the backdrop close it; a dialog with `data-open`, the
one a refused password came from, opens with the page. Once its form is sent its confirming
button says "Releasing…", `aria-busy`, and Cancel is `aria-disabled` and Cancel, Escape and the
backdrop do nothing until the answer replaces the page, as the dialog rule of `design/DESIGN.md`
says. Without it the buttons open nothing, so releasing from the page needs the script.

**Following a release has one, `/assets/release-follow.js`**, served the same way, and loaded only
by Settings › Release while a release runs or a request waits, see "Following a release" under
"The release page". No inline script: without it the page shows the release as it was when it was
loaded, with a Reload link.


**Where this stops being the right tool**, written down now so it is recognised rather than
discovered. It holds while the front page is something you read and click through. The moment you
want to act on a card without leaving it, mark something done, edit a value inline, watch a number
change, you are building an application and templates start to hurt. There are three stages and
each is cheap to enter the day it is needed: templates with plain form posts, which covers more
than it sounds like; htmx, one script tag and still no build step, which is the natural next step
for a page rendered on the server; then a real framework if the front page becomes an application
in its own right. Unlike the user id this is cheap to be wrong about, since the front page is one
page in one service.

---

## What a feature exposes for the front page

Optional, per feature, and not a contract. When you build a feature you decide whether anything
of it belongs on the front page. If it does, it exposes an endpoint returning display data, and
the core calls it with your token forwarded.

It returns data, not rendered output. The core decides how it looks, which is what keeps the page
coherent rather than a patchwork, and what keeps the endpoint useful to anything else that might
want to read it later.

Nothing is required. A feature with nothing worth showing exposes nothing, and the registry
records which features have one and where. Whether something in a feature needs the person, the
dot on its link in the nav, is a different endpoint that the browser asks and the core never
calls, see "The attention endpoint" in `High-level/docs/feature-contract.md`.

**There is no shared display shape, and there is not going to be one.** Each feature exposes
whatever its own data naturally is, and the core gets rendering written for that feature
specifically. Putting a feature on the front page means editing the core: a call, a type for what
comes back, and a piece of template. That is the intended workflow, not a cost being tolerated.

```json
{ "active": 4, "due_today": 2, "next": "Finish the invite flow" }
```

That is what desk happens to send. It is not a format. The next feature sends something else,
shaped by what it actually has, and the core learns to render that too.

Each feature's shape is still a contract between two languages, one feature at a time, so a feature
on the front page commits a fixture of its data with the contract fixtures in
`High-level/docs/platform-architecture.md`. The feature's tests check its real response against it
and the core's tests read it into the type the card renders, so drift fails a test rather than
blanking a card.

The alternative is a common vocabulary every feature conforms to, some arrangement of titles and
counters and lists, so that the core can draw anything without being touched. It is the same idea
as the generic search envelope in `High-level/docs/feature-contract.md`, and it is rejected for
the same reason: flattening every domain into one shape loses exactly the structure that made the
thing worth putting on the page, and the abstraction buys nothing except not editing a codebase
that is one person's and sitting right there.

What that costs, plainly: the front page grows with the number of features rather than staying
fixed, so each one adds a small amount of permanent code to the core. At five or ten features that
is a handful of functions. It would be the wrong trade in a system with a hundred of them.

**The line that keeps this honest is that a feature sends data about its own domain, never
presentation.** The moment a payload carries a colour, a width, an ordering, or a string meant to
be shown verbatim, the feature is remote controlling the core's page and the whole reason for
sending data rather than rendered output is gone. The core reads domain data and decides
everything about how it looks.

**The calls are concurrent and have a deadline**, on the order of five hundred milliseconds each.
Without one, a down feature costing its piece rather than the page is not actually true. A feature
that misses the deadline gets a visible placeholder saying it could not be reached, rather than
disappearing, because a card that silently vanishes is how something stays broken for a week
without being noticed.

**The core calls with the user's token in an `Authorization` header**, since it has no cookie jar
of its own. The same endpoint receives it in a cookie when a browser asks. A feature accepts
either, see `High-level/docs/feature-contract.md`.

**A redirect is never followed, and an answer is capped at 64 KiB.** The request carries the
user's token, so following a redirect would carry it to an address the registry did not name; a
redirect, like any status other than 200, makes the feature unavailable. Display data is a handful
of fields, so an answer over 64 KiB, or one that is not JSON, is unavailable too. Each failure is
logged once with the feature's name and the reason, never the token, and the user sees the same
placeholder whatever the reason. The fetching is `display::fetch_all` in `src/display.rs`, with
the deadline, `DISPLAY_DEADLINE`, as a parameter so the tests can pass a short one.

**The deadline is 500 ms, and only the browser tests' stack waits longer.** `CORE_DISPLAY_DEADLINE_MS`,
read at start by `display::deadline_setting` as `CORE_BACKUP_STATUS_FILE` is read, sets it: unset is
`DISPLAY_DEADLINE`, 500 ms; a whole number from 1 to 10000 is that many milliseconds; anything else
stops the core with a message naming the setting, rather than running on a guess. The hosted copy
and the plain dev stack leave it unset. The stack the browser tests start, in Dev flow's check
(`.devflow/check.sh`) and in CI's `e2e` job, sets 3000, so a busy machine answering in 786 ms to
1351 ms, as seen under load, does not turn the tiles the tests look at into "could not be reached";
3000 stays under Playwright's 5000 ms for an expect. A longer wait everywhere would make Home slow
for the owner whenever one feature is. That a feature missing the deadline is shown as not reached
is proven in `tests/front_page.rs`, which sets the deadline per test, not in the browser tests.

**Dev flow and review are the features on Home.** Dev flow's data is "Needs you", the workers and
what happened: `needs`, the
count of what needs the person, the one number the menu says too, and the first three items of
its list in the list's order, each a `kind` from a fixed list, its title, project, feature and the
`path` of its page, with the flags for a stale picture, an expired link and the Claude login. Its
`workers` are each project's workers, as Dev flow works their states out, `WorkerStates` in its
`src/DevFlow/Jobs/`: names of a state, a reason and what is done, a time in RFC 3339 in the
offset of the user's zone, which Dev flow holds, and titles, never sentences. The core writes the
words and says a time as wall clock in the offset it came in, "today 18:00", `WorkerRow` in
`src/cards.rs`; a state it does not know makes the data not fit, and a reason it does not know
still shows the worker, on hold. Last, `recent`, what happened since midnight yesterday in the
user's zone, newest first and at most five, each a `kind` from a fixed list, `cards_merged`,
`feature_merged`, `feature_approved` or `card_stopped`, how many cards, the title it is about, the
project, a time and its page, and `week`, the last seven days, today last, each a day and how many
cards were done on it, as `WhatHappened` in Dev flow's `src/DevFlow/Reading/` counts them: a card
is done when it is merged into its feature's branch or, on its own, into the default branch, and
the owner's own steps are none. The core writes the words, `Happening` and `WeekDay` in
`src/cards.rs`, says a time as wall clock in the offset it came in today and as its date before,
and counts the week's total for its heading. A
kind is a name, never words to show: the core writes what it is and the word on the right,
`NeedKind` in `src/cards.rs`, and a kind it does not know makes the data not fit, so the
placeholder, until both sides learn it. A path not under `/devflow` is drawn without a link, so a
feature can only send the person to its own pages. Review's card is how review comes to the owner,
the count due now. Canary, the first, which proved the pattern, has left Home: its display endpoint
and fixture stay, as the proof that another language can do it, and the registry no longer names
it. A feature's card is two pieces of the core: a type in `src/cards.rs` that its display data
deserialises into, `ReviewCard` and `DevFlowCard`, and its branch of `templates/front.html` that
renders it. `Card::from_fetched` picks the type by the feature's registry prefix, which is
unique, rather than by its name, and `Home::of` puts each in its place by the same prefix. A type refuses any other shape, an unknown field included, and
only a JSON object reads at all, since serde would otherwise fill a struct from an array by
position. Every value goes through askama's escaping; nothing a feature sends is marked safe.

**A feature without a card gets the placeholder too.** Data that does not fit its type, and a
feature with a display endpoint the core has no card for, show the same muted card as a feature
that could not be reached, with the registry's name and "could not be reached", Dev flow's and
review's in their own place and any other in a row under them. Visible beats vanished in all
three, for the reason above, and the log says which it was. The page asks again on every load and
caches nothing.

## The backup line on the front page

The hosted copy's backup job writes a status file after every attempt, see "Backups" in
`infra/hosted/README.md`. The settings page has one quiet line saying when the last backup
succeeded, "Last backup 5 hours ago", with the exact time in UTC in the element's `title`. It turns
amber, led by the status dot, when the backup needs the owner, and then Home has it too, last: the last success is more than 26
hours old, the last attempt failed, none has succeeded yet, or the file cannot be read. The
backup job also tells the owner, through the notification service, with the same 26 hours: a
failed attempt at once, and, when no attempt has been made for 26 hours, "No backup for 26
hours", a notification each attempt puts 26 hours ahead of itself and the next one replaces. Both
lead here, to `/settings`. What neither catches is the whole Mac mini being off, since the service
is silent too; then this line is how it gets seen, the next time the platform is opened. See
"Backups" in `infra/hosted/README.md`.
The line is in the settings page's System card, see "The settings page" above, and Home shows it
only while it needs the owner, since a fine backup is nothing to act on.

**What it reads.** `CORE_BACKUP_STATUS_FILE`, an absolute path, is the file; the hosted compose file
mounts the job's volume read only into the core and sets it to `/status/backup.json`. Unset, which
is the laptop, CI and the runner's stack, nothing is read and the page says nothing about backups;
a relative path stops startup naming the setting. The file is read on every load, at most 4 KiB,
into a type that refuses an unknown or a missing field, as the cards do. The state is
`backup_status::state` in `src/backup_status.rs`, a pure function of the file's content and now,
which the handler passes in. 26 hours rather than 24, so a nightly run that takes a little longer
than the last does not flicker; a success more than five minutes ahead of now is not believed,
since it would read as fine forever. Reading never fails the page: every problem is the attention
state, "Backup status cannot be read", the same stance as a feature's placeholder above.

**It is an operator's signal, shown to every account for now.** Whether the platform's backups run
is the owner's concern, not each user's; it is on the front page for every logged in account
because there is only the owner's. When a second account exists it belongs to an operator's view,
which is recorded in the feature's issue and not built.

**A file, not a call or a table.** The job is a shell script on a schedule, not a service: a call
would need it to listen, and to be up when the page loads. A table would give the backup role a
write grant on a database it should only read, and put the record of whether backups work inside
the thing being backed up. A file in a volume the job writes and the core only reads keeps each
side to what it already does, and says the truth even when Postgres is the thing that is down.

## The release page

Settings › Release, `/settings/release`, is where the owner sees what runs on the hosted copy and
what a release would bring, `src/release_page.rs` and `templates/release.html`, reached from the
row "Release", "Put a new version of the platform into use", in the settings page's System card.
It never talks to GitHub or to the release program: it reads what the program last wrote in the
folder they share, see "Releasing from a page" in `infra/hosted/README.md` for the program and its
files. Top to bottom: **Running**, the running commit's first 12 characters in the mono font, when
it was released and the previous release; **New on main**, the newest `main` and each merge since
what runs, its subject and its commit, or "Nothing new since the running release"; **Last
release**, its state as the design's status label, released as Done, running as Running, rolled
back as Needs you and failed as Failed, then its commit, when it started and, once it has, ended,
and how it went, see "Following a release" below, or "No release has run from this page yet."
while there is no `status`; then when `main` was last checked. Each time is relative, with the exact time in UTC in its
`title`, as the backup line's. Release, the page's one primary button, is the action of New on
main, and "Release <previous, 12 characters> again", a secondary one, the action of Running, see
"Releasing" below. Like every core page under Settings it needs a user's session and names no
level, so an agent token never opens it, carries `current="settings"`, and starts with the path
"Settings / Release".

**What it reads.** `CORE_RELEASES_DIR`, an absolute path, is the folder; the hosted compose file
mounts the Mac mini's `~/platform-releases` into the core alone at `/releases` and sets it there.
Unset, as on the laptop, the page says "Releasing from this page is not set up on this copy." and
reads nothing; a relative path stops startup naming the setting. The browser tests' stacks set it
to a folder of their own, see "The test stack's releases folder" in `e2e/README.md`. Each time the
page is asked for, `releases::read` in `src/releases.rs` reads `available`, `status` and `history`
once each, at most 64 KiB of each, `history` its last 64 KiB since it only grows, and `log` as
"Following a release" says, and only a regular file, so a pipe or a folder at the path is never
waited on. Each line is a key and its
value after the first space: a key the core does not know is ignored, a value that is missing or
does not read, a commit that is not 40 lowercase hex or a time that is not RFC 3339, is "not
known", and a line the limit cuts is left out. A file that is missing, cannot be read, or holds no
line the core knows is not known as a whole; with neither `available` nor `status` known the page
says "The release program has not written anything yet. Is it installed?" When the running
release was made is the newest `released` line of `history` for it, or the end of `status` when
that release is the one running. Reading never fails the page, the stance of the backup line
above.

**Files, not a call**, for the reason the feature gives: the program runs outside Docker, as the
owner's user, and anything that let a container call it would let whoever gets into a container
reach the computer. The core and the program each write only their own files, the program each
by renaming a temporary one into place and the core its `request` by hard linking one, so neither
reads half a file.

**Releasing.** Release is offered when `available` names a newest `main` that is not the running
commit, and "Release <previous> again" when it names a previous release that is not the running
one; neither while `status` says `running` or a request waits, and the page says instead "A release
is asked for or running. Another can be asked for when it ends." A request waits while a `request`
is there, anything at the path, which the program has not taken yet, and while the core has not
seen the program answer the one it wrote last: the program removes `request` when it takes it
and writes `status` a moment later, so in between the folder says that nothing waits and nothing
runs. The core remembers, in memory, when it wrote the request and the `started` that `status`
had then, `Asked` in `src/release_page.rs`, and counts it as waiting until `status` has another
`started`, whether the program runs the request or refuses it, or two minutes have passed, since
the program starts within a minute. `started` is compared for being another, never for being
later, since the two clocks are not the same. Only one core runs, and one that restarted meanwhile
did so because the release runs, which `status` then says. The page, the `POST` and the status
route all count it the same. Each opens its dialog, the native modal `dialog` by
`/assets/release.js`, see "The core's frontend": "Release <12 characters>?", the merges it brings,
"A backup is taken before anything changes.", the field "Current password", then Cancel and
Release, the commit in the title in the mono font and its own case, since the heading font's capitals
would make it another; or "Release <12 characters> again?", "This puts the previous version back. A migration
since it is not undone, so the release may refuse.", the field, Cancel and "Release again". Each
form posts `commit`, the whole 40 characters, and `current_password` to `POST /settings/release`.

**What the `POST` checks**, in the order of what each costs, all of it behind the Origin check and
with a user's `Session`, so an agent token of any level, in the header or the cookie, is sent to
the deciding endpoint before its body is read and writes nothing:

1. the setting: unset, the answer is 404 and the page saying it is not set up;
2. the folder, read again now, as the page reads it: while a release runs or a request waits, 409
   and the page with "Error: A release is asked for or running. …";
3. the commit: 40 lowercase hex, and the newest `main` or the previous release as `Offers` in
   `src/release_page.rs` offers them from that reading, never what runs; anything else is 422 and
   "Error: Only the newest main or the previous release can be released here.";
4. the current password, as the agent keys page checks it, an account that is gone or not active
   answered as a wrong password after a hash is verified: a refused one is 422, the page with its
   dialog open again, `data-open`, and "Current password is incorrect." under the field, the form
   empty. Nothing of the password is logged.

Then `releases::write_request` writes `request` as `release <commit>` and a newline, to
`.tmp.request.<random>` in the folder, synced, hard linked to `request` and then removed, and the
answer is a redirect to `/settings/release?asked=1`, which says "Release asked for. It starts
within a minute.", so a reload never posts again; the program takes the request at its next start, within the minute. A
write that fails is logged, the temporary file removed, and the page says the core could not write
in the folder. A link never replaces what is at the path, so a request that waits is never
overwritten: a link that fails because `request` is there is answered as while a request waits,
409 and "Error: A release is asked for or running. …", and the core writes nothing. Two askings at
the same moment are taken one after the other, since the core holds what it remembers of the
request it wrote from the checks to the write, so the second finds the first waiting; the link
refuses one the folder has whatever wrote it.

**Following a release.** `GET /settings/release/status` answers how the release goes as JSON,
with `Cache-Control: no-store`: `state`, `commit`, `step`, `started`, `ended`, `exit` and
`message` as `status` has them, each null when it is not known, the times in RFC 3339; `log`, the
last 200 lines of the folder's `log`, read from its last 64 KiB; `steps`, each `==> ` line of the
whole log, without it, read in pieces up to 64 MiB so a long build's output never hides the first
steps; and `requested`, whether a request waits, as "Releasing" above counts it, a request the
program has taken but not yet answered included, so the follower never stops in between. It
takes a `Session`, as the page does, so an agent token, in the cookie or the header, is sent to
the deciding endpoint as from the page, and without the setting it is 404. While a release runs the last release's card shows its steps as an
ordered list, the newest last and it alone marked Running, the last `release:` line under them, and
the log under a native `details`, "Technical details"; the card then takes a row of its own. While
a release runs or a request waits, the card carries `data-follow` and `data-started`, the release's
`started`, and the page loads `/assets/release-follow.js`: 3 seconds after the page loads, and 3
seconds after each answer, never while one is awaited, it asks the status route. While the same
release runs it redraws the steps, the message and the log in place; once nothing runs and no
request waits, or another release has started, it loads the page again, without its query, so
"Release asked for" is not said twice, and stops, the page then showing how the release ended and
what can be released now from the same files. An answer that fails, is not 200 or is not the JSON,
or takes longer than 10 seconds, as while the platform restarts during the release, shows "The
platform is restarting…" and the asking goes on, never an error, until it answers again. Without
JavaScript the card says it shows the release as it was when the page was opened, with a Reload
link. Each ending, as "Releasing" in `infra/hosted/README.md` says what it means:

- **released**, Done: "<the commit's 12 characters> is running."
- **rolled back**, Needs you: "The new version did not answer, so <what runs, 12 characters> is
  running again.", then the message, `release.sh`'s "rolled back: …";
- **failed**, Failed: the message, and, when a `release:` line of the log or the message names "the
  backup taken", as `release.sh` does after a failed migration or when the database is ahead of the
  previous version, "Read 'Releasing' in infra/hosted/README.md before releasing again."

Each shows the log under "Technical details". Telling the owner when a release is done waits for
the notifications service.


---

## Made up data on the front page

A copy of the platform, which Dev flow starts with `DEVFLOW=1` to try a feature or take its
pictures, holds only the made up data `demo/seed` fills it with, see `demo/README.md`. The core reads
`DEVFLOW` once at start, `AppState::made_up`, and with `1` Home says so in one line under its title,
"Made up data", the only place anything says it; without it, as on the hosted copy and in the end to
end stack, it says nothing. It is no setting of the core's own, since it is the copy's start that
sets it, for every service.

## Libraries the core is built on

**axum for HTTP**, on tokio. Chosen because it is built on tower rather than its own middleware
system: the hand written auth, session checks and token handling, becomes ordinary tower layers
and extractors, and `tower-http` covers the generic ones. Handlers are plain async functions, with
little macro machinery hiding the request pipeline. It pairs naturally with sqlx on the same
runtime and with the Rust template engines for the core's own HTML. Actix-web was the close
alternative, equally mature and marginally faster, which does not matter at this scale, but with
its own middleware model. Rocket's batteries, mainly sessions and auth helpers, are the part this
project writes by hand anyway. Cheap to reconsider now, expensive once auth middleware exists.

**sqlx for Postgres**, on the same tokio runtime. Chosen because it is a driver, a pool and a
migration runner in one crate without being an ORM: every query is plain SQL, which the core's
small and security critical set of queries wants visible. Its `query!` macros are used from the
first query. They check each one against a real database at compile time, so a wrong column or
type is a build error rather than a login failing at runtime. They cannot see permissions, so a
query the app role is not granted still compiles and fails when it runs, which is where the grants
are meant to bite. Its migrations are plain numbered SQL files, as
`High-level/docs/platform-architecture.md` requires, embedded in the core binary and applied by
its `migrate` subcommand as the owner. Its documented habit of migrating at startup is not
followed, because the app role cannot migrate. `sqlx-cli` is used only to write the macros'
offline cache, `.sqlx/`, which is committed so the core builds without a running database. The
`migrate` command is always built from that cache, with `SQLX_OFFLINE=true`, because the macros
check against the tables it creates, which a fresh database does not have yet.
tokio-postgres was the close alternative, nearer the protocol, but it needs a pool and a migration
runner added and checks nothing before runtime. Diesel puts a DSL where the SQL should be and is
synchronous at its core, and SeaORM writes migrations in a DSL, which the platform rules out.

**askama for the core's HTML.** Templates are compiled into Rust at build time, so a misspelt
field or a missing variable is a build error, in the same spirit as sqlx's macros, and every value
is HTML escaped unless a template says otherwise. They live in `Core/templates/`, with one base
layout the pages extend. A page is returned through a small `Page` wrapper in `src/pages.rs`, which
turns a render error into a 500. Tera and minijinja were the alternatives, both rendering at
runtime, which buys reloading templates without a rebuild and loses the build time check; the core
has a handful of pages, so the check is worth more.

**RustCrypto's `argon2` for passwords**, with its defaults: Argon2id, 19 MiB, two passes, one lane,
OWASP's minimum. Pure Rust, so nothing to link, and it stores PHC strings, which carry their own
parameters, so raising them later leaves old hashes verifiable, which the password rules rely on
to need no rehashing. Hashing and verifying are CPU bound for tens of milliseconds, so both run in
`spawn_blocking`, off the threads serving requests.

**jsonwebtoken for the tokens**, version 11 with only its `rust_crypto` backend, pure Rust like
`argon2`, rather than `aws_lc_rs`, which is a C build on every machine. It signs and checks EdDSA
and computes the key id as an RFC 7638 thumbprint, so neither is written by hand. Its `rsa`
dependency carries an unfixed timing advisory and is compiled but never called, since only EdDSA is
accepted. **ed25519-dalek** turns the seed into the PKCS#8 form `jsonwebtoken` takes; it is the
copy `jsonwebtoken` already uses, so there is one. **axum-extra**, with only its `cookie` feature,
builds and reads the session cookies, so their attributes are never formatted by hand.
**form_urlencoded**, already in the tree through axum, encodes a return path again when a redirect
carries it on.

**reqwest for calls to other services**, at 0.13 with its default features off, so there is no
TLS and no `aws-lc-rs` C build, which the core already avoided for `jsonwebtoken`; upstream calls
are plain HTTP by the rule in "Routing". One client is built in `AppState::new`, from
`src/http.rs`, so its connections are pooled and every call shares its policy: redirects are never
followed and the system's proxy settings are ignored. The alternative was the `hyper-util` legacy
client already in the tree, lower level and more code to own for a pool and for the redirect and
proxy policy, which reqwest already has. The deadline and the body limit are not reqwest's: the
deadline is `tokio::time::timeout` around the whole exchange and the limit is counted chunk by
chunk, both in `src/display.rs`.

**toml** parses the feature registry with serde, at 0.8, the copy sqlx already brings in, so
nothing new is compiled; the 1.x line would be a second copy. **serde_json** writes the key set's
body, reads features' display data and reads the contract fixture in tests, at 1.0, the copy axum
already brings in.

**Rust itself is pinned**, in `Core/rust-toolchain.toml`, so the laptop, the Mac mini and
continuous integration build with the same compiler, and a new stable release cannot turn clippy
red on a push that changed nothing. Moving to a newer Rust is a commit of its own.

---

## What we are not doing

Recorded so it does not get re proposed without new information.

**Letting `nav.js` refresh the session in the background.** It would make token expiry genuinely
invisible to features, since every feature already includes the script. It is not done because the
nav rendering and linking and doing nothing else is what keeps pulling a feature out to deleting
two lines, and an auth helper riding along is exactly the drift that rule exists to prevent. See
the nav in `High-level/docs/platform-architecture.md`.

**Audience scoped tokens, one per feature.** One cookie on the whole domain means every feature
backend receives a credential that would also work against every other feature, so features not
calling each other is a topology rule rather than something cryptography enforces. Per feature
tokens are the real answer and are where the scopes in the registry manifest eventually lead. Not
built now, because it is a token exchange mechanism to design and every feature is the owner's own
code. An agent's token is not this either: its level, `read`, `change` or `everything`, is the
platform's scoping, the same on every service, and says how much an agent may do, not which
feature it may reach. Every route names the level it requires, or none and refuses agent tokens,
see "A third way, an agent's token" in `High-level/docs/feature-contract.md`; an audience per
feature stays unbuilt.

**A revocation feed, so a session can be killed instantly.** Every version of this works the same
way: the verifier has to learn something the token cannot tell it, so it is either a lookup on
every request or a list the core publishes and each service caches. The cheapest shape is a
session epoch per account, one integer, bumped to invalidate everything that account holds. It is
not built because thirty minutes is an acceptable window here, and because the token already
carries the identifiers that would make adding it later a small piece of work rather than a
migration. Whatever is built has to serve stale on a core outage, since failing closed would mean
the core going down logs the whole platform out. The case that comes closest to justifying it is
password reset, and the reasoning for that sits with reset rather than here.

---

## What shapes the core from elsewhere

All in `High-level/docs/platform-architecture.md`:

- The core is Rust, and why.
- The core track goes first, and what is in it.
- Multi user from the start, and isolation enforced by the datastore rather than by query
  discipline. That binds the accounts schema and how the core connects to it.
- Notification delivery is its own service, not this one.
- Profile lives in the brain, which fixes the account versus person line.

And in `High-level/docs/feature-contract.md`: both directions of the two contracts carry a
verified user identity, which the core is what issues.
