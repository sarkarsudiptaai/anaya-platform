# Anaya Gateway (5000) — Route Table

Single entry point for all 17 services. YARP reverse proxy
(`Yarp.ReverseProxy` 2.3.0), port **5000**. No database, no SQL file, no
domain/application/infrastructure layers, no outbox/inbox, no consumers, no
events, no Swagger of its own (each service keeps its own).

## Prefix → service

Every route strips its prefix (`PathRemovePrefix`), so the downstream service
sees its own routes unchanged. Example: `GET /catalog/api/brands` →
`http://catalog-api:5002/api/brands`.

| Public prefix | Service | Cluster address (docker network) |
|---|---|---|
| `/identity/api/auth/*` | Identity (auth only, anonymous — see below) | `http://identity-api:5001/` |
| `POST /identity/api/tenants` | Identity (tenant registration, anonymous) | `http://identity-api:5001/` |
| `/catalog/api/storefront/*` | Catalog storefront reads incl. tax-rates (anonymous, C6/G2 + C7) | `http://catalog-api:5002/` |
| `/pricing/api/storefront/*` | Pricing storefront prices (anonymous, C6/G2) | `http://pricing-api:5003/` |
| `/inventory/api/storefront/*` | Inventory storefront availability (anonymous, C6/G2) | `http://inventory-api:5006/` |
| `/customer/api/storefront/*` | Customer storefront OTP/me (anonymous at gateway; customer JWT validated by service, C6/G3-G5) | `http://customer-api:5011/` |
| `/orders/api/storefront/*` | Orders storefront own-orders + COD checkout (anonymous at gateway; customer JWT validated by service, C6/G5 + C7) | `http://orders-api:5009/` |
| `/identity/*` | Identity | `http://identity-api:5001/` |
| `/catalog/*` | Catalog | `http://catalog-api:5002/` |
| `/pricing/*` | Pricing | `http://pricing-api:5003/` |
| `/procurement/*` | Procurement | `http://procurement-api:5004/` |
| `/production/*` | Production | `http://production-api:5005/` |
| `/inventory/*` | Inventory | `http://inventory-api:5006/` |
| `/warehouse/*` | Warehouse | `http://warehouse-api:5007/` |
| `/pos/*` | POS | `http://pos-api:5008/` |
| `/orders/*` | Orders | `http://orders-api:5009/` |
| `/returns/*` | Returns | `http://returns-api:5010/` |
| `/customer/*` | Customer | `http://customer-api:5011/` |
| `/finance/*` | Finance | `http://finance-api:5012/` |
| `/gst/*` | GST | `http://gst-api:5013/` |
| `/planning/*` | Planning | `http://planning-api:5014/` |
| `/exceptions/*` | Exceptions | `http://exceptions-api:5015/` |
| `/reporting/*` | Reporting | `http://reporting-api:5016/` |
| `/integration/*` | Integration | `http://integration-api:5017/` |

All 17 ports were verified against each service's own `launchSettings.json`
and `Dockerfile` (5001–5017, no mismatch). Cluster addresses are the
docker-compose service DNS names, NOT localhost — the gateway runs in the
same docker network as the services.

Routes are matched in the order listed in `appsettings.json`, so the
anonymous routes come FIRST: the two Identity routes and the five narrow
storefront routes (`/<service>/api/storefront/**`, C6/G2–G5). Otherwise the
general authenticated catch-all routes would swallow them before they were
reached. No gateway rate limiting yet (gap G8) — bounded inputs and OTP
limits only; see `STOREFRONT_EXIT_CHECK.md`.

## Auth rule

- Every proxied route requires a valid platform JWT (Issuer
  `anaya-identity`, Audience `anaya-services`, validated locally against the
  shared signing key) — enforced by the per-route `AuthorizationPolicy:
  "AuthenticatedUser"` in `appsettings.json`. No token → 401, before anything
  is forwarded.
- Exceptions, anonymous at the gateway by necessity (no staff token):
  - `POST /identity/api/auth/login`, `/identity/api/auth/refresh`,
    `/identity/api/auth/logout` — sign-in and token management. The
    downstream Identity service enforces its own rules from there.
  - `POST /identity/api/tenants` — tenant self-registration (Identity's
    `TenantsController.Create` is `[AllowAnonymous]`). Only POST is anonymous;
    `GET /identity/api/tenants/{id}` still requires authentication.
  - The five storefront prefixes above (C6/G2–G5): public catalog/price/
    availability reads (explicit tenant/store GUIDs) and customer-JWT
    routes. The services validate the customer token (issuer
    `anaya-customer`, audience `anaya-storefront`) where required; a staff
    JWT does not work there, and a customer JWT does not work on staff
    routes. Nothing else was weakened.
- `/health` and `/health/ready` are anonymous. `/health/ready` → 200 means
  the gateway itself is up; it checks NOTHING downstream — a downstream
  service being down does not make the gateway unhealthy. A call to a down
  service fails on its own (502).
- Deliberately NO fallback authorization policy: a fallback would challenge
  the anonymous routes too, and YARP routes without an AuthorizationPolicy
  carry no authorization metadata for the fallback to skip.
- The `Authorization` header is forwarded downstream unchanged (YARP
  default — it copies all headers except hop-by-hop ones), so each service
  still sees the caller's token and enforces its own permission policies
  (`catalog.read`, `pos.write`, …). The gateway does NOT check `perm` claims.
- The gateway fails fast at startup if `Jwt:SigningKey` is missing or under
  32 chars — the same rule every service enforces.

## How a client calls through the gateway

```powershell
# 1. Sign in through the gateway (anonymous route, no token yet).
$login = Invoke-RestMethod http://localhost:5000/identity/api/auth/login `
  -Method Post -ContentType "application/json" -Body (@{
    authorizationCode = "<code-from-keycloak>"; redirectUri = "<redirect-uri>"
  } | ConvertTo-Json)
$token = $login.accessToken   # field name per Identity's Login response

# 2. Call any service with the same token, prefixed by the service name.
$h = @{ Authorization = "Bearer $token" }
Invoke-RestMethod http://localhost:5000/catalog/api/brands -Headers $h
Invoke-RestMethod http://localhost:5000/pos/api/day-sessions -Method Post -Headers $h -Body (@{
  tillId = "<till-id>"; openingCash = 5000 } | ConvertTo-Json)
```

Direct per-service ports (5001–5017) keep working for local development; the
gateway is the single entry point for anything outside the docker network.

## Running it

```powershell
# From host (Development):
cd src\Services\Gateway\Anaya.Gateway
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --urls http://localhost:5000

# In docker (needs the services on the same network to forward to):
docker compose up -d gateway
```

Health: `GET http://localhost:5000/health` → 200,
`GET http://localhost:5000/health/ready` → 200.

## Known limits

- No rate limiting, no request/response transformation beyond the prefix
  strip, no Swagger aggregation, no caching.
- One destination per cluster (no load balancing); adding a second replica
  is a config change in `appsettings.json`.
- `pricing-api` was newly added to `docker-compose.yml` with this gateway
  (it previously ran from host only) — its exit check still says "run from
  host", so confirm it starts clean in docker (`docker compose up -d
  pricing-api`, then `GET http://localhost:5003/health` → 200) before
  relying on the `/pricing` route.
- Authenticated forwarding to a live downstream was NOT proven in the
  build VM (no downstream services run there) — only that anonymous proxied
  calls are rejected with 401 before proxying. Prove the forward on a
  machine with the stack up: sign in through the gateway, then call
  `GET http://localhost:5000/catalog/api/brands` with the token and expect
  the Catalog response.
- A 401 on an anonymous proxied call proves auth is enforced, NOT that the
  route resolves — route resolution is only proven by an authenticated call
  reaching the downstream service.
