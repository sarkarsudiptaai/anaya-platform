# Clients setup — Admin web-driven (2027-01-01)

No hand-edited `.env.local` tenant/store. Everything from
**Administration → Clients setup** (`/app/admin/clients`).

## Steps

1. **Storefront** — pick store (live list), shop name, switch
   *Storefront enabled* on, **Save**, then **Test connection**
   (proves anonymous config discovery + public catalog read via Gateway).
2. **Client versions** — WPF POS / Android handheld minimum versions;
   enrolled devices below minimum are flagged on the same screen.
3. **Enrol WPF POS / Android handheld** — create device (store/till,
   price list), copy the one-time enrolment code into the app.
   Revoke / reissue any time. Same admin as Tills & devices.

## How it works

- Config lives in audited platform settings (category `CLIENTS`,
  keys `clients.storefront`, `clients.versions`); writes need
  `platform.config.manage`, device enrolment `pos.device.manage`.
  No secrets stored or shown.
- Storefront discovers tenant/store/shop name from
  `GET /identity/api/storefront/config` via the Gateway (anonymous,
  rate-limited, public ids only; `?tenantId=` selects in multi-tenant
  hosting, otherwise most recently updated enabled config).
  Cached 30s — Admin changes land without restart.
- Storefront env is bootstrap/fallback only: `GATEWAY_URL`
  (default `http://localhost:5000`); `NEXT_PUBLIC_TENANT_ID/STORE_ID`
  pins are optional fallback, Admin setup wins.
- Not set up → storefront shows honest "not set up" guidance pointing
  to Administration → Clients setup. Never fake products.
