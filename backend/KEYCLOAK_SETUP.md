# Keycloak — OAuth provider setup for Identity

**Decision: Keycloak (Babi, 2026-11-21).** Self-hosted, Apache 2.0, $0
licence; realms per tenant map to Anaya's B2B multi-tenant model. No code
change was needed — Identity's `OidcAuthProvider` is generic OIDC, so only
the four `OAuth:*` values change. Switching provider later is still
config-only.

## The four config values (local dev)

| Setting | Value |
|---|---|
| `OAuth:Provider` | `keycloak` (a name; any value works) |
| `OAuth:Authority` | `http://localhost:8080/realms/anaya` |
| `OAuth:ClientId` | `anaya-web` (suggested — see Step 3) |
| `OAuth:ClientSecret` | from the client's Credentials tab in the Admin Console — environment only, never committed |

Production: same shape, `Authority` becomes
`https://<your-keycloak-host>/realms/anaya`.

## What is already wired

`docker/docker-compose.yml` has a `keycloak` service
(`quay.io/keycloak/keycloak:26.8`, `start-dev`, host port 8080, data in the
`kcdata` volume). Admin Console: http://localhost:8080/admin — user `admin`,
password `admin_dev_only` (dev only). It uses the embedded dev database;
production should use Postgres (see the note at the end).

**Topology that matters:** the Identity API reads the token endpoint, JWKS
URI and issuer straight from Keycloak's discovery document, and the token's
issuer must match it. So the API and the browser must reach Keycloak at the
**same host**. Locally that means: Keycloak in Docker, **the Identity API
run from the host** (`dotnet run --project
src/Services/Identity/Anaya.Identity.Api`), everything via
`http://localhost:8080`. Do not run the API inside compose for the login
step without the note at the end of this guide.

## Step 1 — Start Keycloak

```bash
cd anaya-service-template
docker compose -f docker/docker-compose.yml up -d keycloak
# Wait ~20 seconds for first start, then:
curl http://localhost:8080/realms/master
# expect a JSON document with "realm": "master"
```

## Step 2 — Create the realm

Admin Console → (top-left realm dropdown) Create realm → Realm name
`anaya` → Create. The realm name is part of the Authority URL, so it must
stay `anaya` unless you change `OAuth:Authority` to match.

## Step 3 — Create the client

Realm `anaya` → Clients → Create client:

- Client ID: `anaya-web` (must match `OAuth:ClientId`)
- Client type: OpenID Connect
- **Client authentication: ON** (confidential client — the API sends a
  client secret; a public client will not work)
- **Standard flow: ON.** Direct access grants: OFF. Implicit flow: OFF.
  Service accounts roles: OFF.
- **PKCE Code Challenge Method: leave blank (not enforced).** The API
  sends no PKCE in v1 — setting S256 here breaks login.
- Valid redirect URIs: `http://localhost:3000/auth/callback` (add the real
  frontend callback when it exists; the value passed to
  `POST /api/auth/login` as `redirectUri` must be one of these)
- Valid post logout redirect URIs: `http://localhost:3000/*`
- Web origins: `http://localhost:3000`
- Leave the client scopes as Keycloak assigns them — the default `email`
  scope is what puts the `email` claim in the ID token, and Identity
  requires that claim.

Save, then open the client's **Credentials** tab and copy the Client secret.

## Step 4 — Point the API at Keycloak

```bash
# Bash:
export OAuth__Provider="keycloak"
export OAuth__Authority="http://localhost:8080/realms/anaya"
export OAuth__ClientId="anaya-web"
export OAuth__ClientSecret="<secret from the Credentials tab>"
# PowerShell:
# $env:OAuth__Provider="keycloak"; $env:OAuth__Authority="http://localhost:8080/realms/anaya"
# $env:OAuth__ClientId="anaya-web"; $env:OAuth__ClientSecret="<secret>"
dotnet run --project src/Services/Identity/Anaya.Identity.Api
```

Restart the API after setting these. (Running under
`dotnet run` uses `appsettings.Development.json`, whose DEV ONLY signing
key is fine for local dev.)

## Step 5 — Create the Keycloak user

The user must already exist in Identity — create the tenant first
(`POST /api/tenants`, exit-check Step 2) or the user
(`POST /api/users`). Then in the Admin Console, realm `anaya` → Users →
Add user:

- Username: anything (e.g. `anaya-admin`)
- **Email: the exact email of the Identity admin/user** — first login
  links the Keycloak subject to that Identity user by email match
- Email verified: ON
- Set a password under the Credentials tab (temporary, no reset required
  for dev). This password lives in Keycloak only — Anaya never sees it.

## Step 6 — Check discovery (30 seconds, catches the common traps)

```bash
curl http://localhost:8080/realms/anaya/.well-known/openid-configuration
```

`issuer`, `token_endpoint` and `jwks_uri` must all start with
`http://localhost:8080/realms/anaya`. If they say anything else, the API
and the browser are reaching Keycloak at different hosts — fix that before
trying a login.

## Step 7 — Log in (no frontend needed)

Open this URL in a browser (one line):

```
http://localhost:8080/realms/anaya/protocol/openid-connect/auth?client_id=anaya-web&response_type=code&scope=openid%20email%20profile&redirect_uri=http://localhost:3000/auth/callback
```

Sign in as the Keycloak user. The browser redirects to
`http://localhost:3000/auth/callback?code=...` — with no frontend running
that page fails to load, which is fine: **the code is in the address bar**.
Copy it immediately (codes live about a minute, single use), then:

```bash
curl -X POST http://localhost:5001/api/auth/login \
  -H "Content-Type: application/json" \
  -d '{"authorizationCode":"<code>","redirectUri":"http://localhost:3000/auth/callback"}'
```

Expect 200 with `{ accessToken, refreshToken, expiresInSeconds, userId,
tenantId, roles, permissions }` — the admin's roles should contain `OWNER`.
Then:

```bash
curl -H "Authorization: Bearer <accessToken>" http://localhost:5001/api/permissions
# expect 200; without the header expect 401
```

That completes Identity exit-check Step 4.

## If it fails

- **500 "OAuth is not configured"** — an `OAuth:*` value is missing. The
  API only reads them at login time, so restart it after setting them.
- **500 "discovery failed"** — Keycloak is not up, or `OAuth:Authority`
  is wrong. Re-run Step 6.
- **401 "Invalid identity"** — bad/expired/reused code (get a fresh one);
  `redirectUri` not in the client's Valid Redirect URIs; the ID token has
  no `email` claim (check the Keycloak user's Email field and that the
  `email` client scope is assigned); or the issuer mismatch in Step 6.
- **401 "No account for this email — ask your administrator."** — the
  email has no user in Identity yet. Create the user first, then log in;
  there is no auto-provisioning in v1.

## API inside Docker (optional)

The compose `identity-api` service has no `OAuth:*` env vars by default,
because inside the container `localhost:8080` is the container itself,
not Keycloak. To run the API in compose with login working, add to
`identity-api`:

```yaml
extra_hosts:
  - "localhost:host-gateway"
environment:
  OAuth__Provider: keycloak
  OAuth__Authority: http://localhost:8080/realms/anaya
  OAuth__ClientId: anaya-web
  OAuth__ClientSecret: <secret>
```

That maps the container's `localhost` to the host, so the published 8080
reaches Keycloak while the issuer stays `http://localhost:8080`. The
host-run path above is the default; use this only if you want the whole
stack in compose.

## Production notes (not for the dev setup)

- Back Keycloak with Postgres: `KC_DB=postgres`,
  `KC_DB_URL=jdbc:postgresql://<host>/keycloak`,
  `KC_DB_USERNAME` / `KC_DB_PASSWORD` — do not ship the embedded dev
  database.
- Run `start` (not `start-dev`) behind TLS, set
  `KC_HOSTNAME=<public host>`, and use a real bootstrap-admin password
  stored in a secret store, not in compose.
- Restrict Valid Redirect URIs to the real frontend callback only, and
  put the client secret in the deployment's secret store.
