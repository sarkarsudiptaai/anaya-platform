# Anaya.Gateway.Tests

Tests for the Anaya Gateway (port 5000) — the YARP reverse proxy that is
the single entry point for all 17 services. No database, no SQL, no
domain/application layers, no outbox/inbox, no consumers, no events.

## Test counts — 48 total, all unit (no DB-gated tests exist)

| File | Tests | What it covers |
|---|---|---|
| `GatewayTests.cs` | 25 | Live in-memory YARP app via `WebApplicationFactory<Program>`: `/health` 200, `/health/ready` 200 (checks nothing downstream), anonymous call to every one of the 17 authenticated prefixes → 401 (one Theory case per prefix — this loop is the proof all 17 routes exist and are all auth-protected), the two anonymous Identity routes (POST `/identity/api/auth/login` and POST `/identity/api/tenants`) route without auth (502, destination unreachable — a 401 there would mean the anonymous route is broken), a valid token with NO `perm` claims passes gateway auth (502, not 401/403 — the gateway checks authentication only; permissions are the downstream services' job), an invalid token → 401, unknown prefix → 404, `/` → 404. |
| `RouteTableTests.cs` | 23 | Static checks on the gateway's `appsettings.json` ReverseProxy section against `GATEWAY_ROUTES.md`: exactly 19 routes (17 authenticated + 2 anonymous) and 17 clusters, every cluster address is the docker-compose DNS name (`http://<service>-api:<port>/`, never localhost — one Theory case per cluster), every route carries the `PathRemovePrefix` transform for its own prefix, the 17 service routes require `AuthorizationPolicy: AuthenticatedUser` while the two anonymous routes carry none, the anonymous Identity routes are listed before the general `/identity/{**catch-all}` route, and the doc's table matches the config row for row. |

## Running

```powershell
dotnet test tests/Anaya.Gateway.Tests -c Release
```

No connection string, no database, no downstream services needed.
`dotnet test` never ran in the build VM (vstest localhost TCP hangs there);
run it on a machine with the stack.

## What the gateway does

- One YARP route + one cluster per service, prefix stripped so the
  downstream service sees its own routes unchanged
  (e.g. `/catalog/api/brands` → `http://catalog-api:5002/api/brands`).
- JWT required on every proxied route (Issuer `anaya-identity`, Audience
  `anaya-services`, validated locally against the shared signing key).
  Two anonymous exceptions, both by necessity (no token yet):
  `POST /identity/api/auth/*` and `POST /identity/api/tenants`.
- `/health` and `/health/ready` anonymous; readiness is 200 while the
  gateway itself is up and checks nothing downstream.
- The `Authorization` header is forwarded downstream unchanged, so each
  service still enforces its own permission policies.
- Fails fast at startup if `Jwt:SigningKey` is missing or under 32 chars.

## What the gateway does NOT do

- No rate limiting, no request/response transformation beyond the prefix
  strip, no Swagger aggregation, no caching.
- No load balancing (one destination per cluster).
- No permission checks — a token with no `perm` claims passes the gateway.

## Unproven (needs Babi's machine, via the gateway exit check)

- Authenticated forwarding to a LIVE downstream: in this VM no downstream
  service runs, so a passed-through call ends at the proxy with 502
  (destination unreachable). That 502 proves the request got past auth and
  the gateway tried to forward it — it does NOT prove the route resolves
  end to end. Prove it with the stack up: sign in through the gateway,
  then `GET http://localhost:5000/catalog/api/brands` with the token and
  expect the Catalog response.
- The 502 assertions depend on fast DNS failure for the compose hostnames
  (`catalog-api` etc.) in the test environment; a slow-resolving DNS
  would make those tests slow, not wrong.
- The `pricing-api` compose service was newly added with the gateway (it
  previously ran from host only) — confirm it starts clean in docker
  before relying on the `/pricing` route (see GATEWAY_ROUTES.md).
- A 401 on an anonymous proxied call proves auth is enforced, NOT that
  the route resolves — route resolution is only proven by an
  authenticated call reaching the downstream service.
