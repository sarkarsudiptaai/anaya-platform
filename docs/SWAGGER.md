# Anaya Swagger / OpenAPI (Slice A, 2026-12-26; single Gateway route fixed 2027-01-01)

Swagger UI is **Development-gated** (house pattern): run services with
`ASPNETCORE_ENVIRONMENT=Development` (the local start scripts do). Outside
Development `/swagger` returns 404, including through the Gateway proxy
routes.

## URLs

| Surface | URL |
|---|---|
| Gateway aggregated UI (all 17 services + Gateway) | http://localhost:5000/swagger |
| Gateway links page (direct service links) | http://localhost:5000/swagger-links |
| Identity | http://localhost:5001/swagger |
| Catalog | http://localhost:5002/swagger |
| Pricing | http://localhost:5003/swagger |
| Procurement | http://localhost:5004/swagger |
| Production | http://localhost:5005/swagger |
| Inventory | http://localhost:5006/swagger |
| Warehouse | http://localhost:5007/swagger |
| POS | http://localhost:5008/swagger |
| Orders | http://localhost:5009/swagger |
| Returns | http://localhost:5010/swagger |
| Customer | http://localhost:5011/swagger |
| Finance | http://localhost:5012/swagger |
| GST | http://localhost:5013/swagger |
| Planning | http://localhost:5014/swagger |
| Exceptions | http://localhost:5015/swagger |
| Reporting | http://localhost:5016/swagger |
| Integration | http://localhost:5017/swagger |

Raw OpenAPI JSON: append `/v1/swagger.json` to any `/swagger` URL above,
via the Gateway aggregated route at
`http://localhost:5000/swagger-docs/<prefix>/v1/swagger.json` (servers
rewritten to `/<prefix>`, so Try-it-out works from the one Gateway UI),
or the plain proxy at `http://localhost:5000/<prefix>/swagger/v1/swagger.json`
(prefixes: identity, catalog, pricing, procurement, production, inventory,
warehouse, pos, orders, returns, customer, finance, gst, planning,
exceptions, reporting, integration). Set `Swagger:ServiceHost` on the
Gateway if services run on another host (links page only).

## Authorize (bearer)

Every service definition declares an HTTP bearer (JWT) scheme. In the UI
click **Authorize** and paste the access token from Identity login
(`POST /identity/api/auth/login` via Gateway, or the frontend session
token). Storefront customer routes take the customer JWT instead
(phone-OTP login in Customer). Permissions are enforced per endpoint —
a valid token without the permission returns 403.

## Try-it-out (one Gateway route)

Open **http://localhost:5000/swagger** only. Pick the service in the
definition dropdown (all 17 + Gateway), click **Authorize**, paste the
Identity JWT once (persisted in the UI), then Try-it-out — calls go
through the Gateway prefix (e.g. `/catalog/api/skus`) and the
authenticated YARP route. If a definition shows 502, that service API is
not running — start all APIs (VS multiple startup), refresh. Direct
service `/swagger` URLs above remain as fallback.

## Gateway rate limiting (G8)

Anonymous storefront routes through the Gateway are fixed-window limited
per client IP: `storefront` 120/min (`RateLimit:StorefrontPermitPerMinute`),
`auth` 30/min (`RateLimit:AuthPermitPerMinute`) on identity auth/register.
Over-limit returns 429. Direct service ports bypass the Gateway limiter —
the Gateway (5000) is the public entry; do not expose service ports.
