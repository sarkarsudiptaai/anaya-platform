# Anaya Web — Frontend Exit Check (prove the foundation end-to-end)

Foundation build, 2026-12-04. Next.js 16.5.0, React 19.3.1, Tailwind CSS 4.3.3,
TypeScript strict, App Router. Location: `frontend/anaya-web/` (in the
anaya-complete tree and on GitHub under `frontend/anaya-web/`).

Babi runs this on his own machine — there is no Keycloak, Gateway or any
service running in Rio's environment, so **no live call was proven here**.
Everything below that says "live" was proven only as far as "the code calls
the right route with the right shape". The live proof is Steps 4–5, on a
machine with the stack up.

## What "pass" means

Pass = all of 1–5 below:

1. `npm install` then `npm run build` → 0 errors, 27/27 pages generated.
2. `npm run lint` → clean. `npm test` (`vitest run`) → 144/144 pass (14 files).
3. `npm run dev`, every route answers (Step 3 table) with the demo badge on
   the dashboards while the backend is down.
4. With the stack up (`docker compose up -d` in anaya-service-template):
   Keycloak login through the app returns a platform JWT and the dashboards
   show live figures instead of the demo badge.
5. One real business flow through the app: tenant created in the app →
   sign in → open a day session → the Cashier dashboard shows the live
   session (see Step 5).

## Step 1 — Build, lint, tests (proven here, 2026-12-04)

```bash
cd frontend/anaya-web
npm install
npm run build   # expect: Compiled successfully, 27/27 pages, 0 errors
npm run lint    # expect: clean
npm test        # expect: 14 files, 144 tests, all pass
```

Route table from the build (verified):

| Route | Kind |
|---|---|
| `/` | Static landing |
| `/login`, `/verify`, `/business-details`, `/set-up-shop`, `/invite-team`, `/getting-started` | Static entry pages |
| `/signup` | Partial prerender (reads `?error=`) |
| `/auth/callback` | Dynamic (Keycloak code exchange) |
| `/app` | Redirects to `/app/dashboard/owner` |
| `/app/dashboard/owner`, `/manager`, `/cashier`, `/stockkeeper` | Partial prerender (shell static, figures stream in) |
| `/app/pos/sell` | Partial prerender — Sell at POS (day step 2) |
| `/app/pos/return` | Partial prerender — Handle a return (day step 3) |
| `/app/pos/close-day` | Partial prerender — Close the day (day step 6) |
| `/app/stock/receive` | Partial prerender — Receive stock (day step 4) |
| `/app/stock/check` | Partial prerender — Check stock (day step 5) |
| `/app/catalog`, `/catalog/brands`, `/catalog/categories`, `/catalog/uoms`, `/catalog/skus` | Partial prerender — Catalog masters hub + one page per master |

## Step 2 — Run it (no backend needed)

```bash
npm run dev   # http://localhost:3000
```

Copy `.env.local.example` to `.env.local` if you change any URL. Defaults
already point at the local stack: Gateway `http://localhost:5000`, Keycloak
`http://localhost:8080/realms/anaya`, client `anaya-web`, app
`http://localhost:3000`. No secrets live in the frontend — the Keycloak
client secret stays in the Identity service.

## Step 3 — Smoke test (proven here, 2026-12-04, backend down)

```bash
# Public pages — expect 200:
curl -o /dev/null -w '%{http_code}\n' http://localhost:3000/login
curl -o /dev/null -w '%{http_code}\n' http://localhost:3000/signup
# ... /verify /business-details /set-up-shop /invite-team /getting-started

# Protected pages without a token — expect 307 to /login:
curl -o /dev/null -w '%{http_code} %{redirect_url}\n' http://localhost:3000/app/dashboard/owner

# Dashboards with any cookie present — expect 200 + "Demo data" badge
# (the gateway is unreachable, so the established demo figures render):
curl -b 'anaya_access_token=dummy' http://localhost:3000/app/dashboard/owner
# ... /manager /cashier /stockkeeper — all four show the badge

# Callback with no code — expect 400 (nothing to exchange):
curl -o /dev/null -w '%{http_code}\n' http://localhost:3000/auth/callback
```

Verified here: all 7 entry pages 200; all 5 `/app/*` routes 307 → /login
without a cookie; all 4 dashboards 200 with the demo badge and the demo
figures in the HTML (₹18,450 / 62 bills, ₹23,450, ₹41,200); `/app` with a
cookie 307 → `/app/dashboard/owner`; landing links to `/login` and `/signup`.

## Step 4 — Live login (needs the stack up)

1. In `anaya-service-template`: `docker compose -f docker/docker-compose.yml up -d`
   (Keycloak, Gateway, Identity at minimum). Follow `KEYCLOAK_SETUP.md`
   Steps 1–6 first if you have not: realm `anaya`, client `anaya-web`
   (confidential, standard flow, no PKCE, Valid Redirect URI
   `http://localhost:3000/auth/callback`), Keycloak user whose email matches
   the Identity admin.
2. In the app: open http://localhost:3000/signup and create the tenant
   (code `ANAYA`, name `Anaya Living`, admin email = the Keycloak user's
   email). Expect a redirect to `/verify`. If the Gateway is down the page
   says so honestly — success is never faked.
3. Click **Sign in with Keycloak** on `/login`, sign in as the Keycloak user.
   Expect a redirect to `/app/dashboard/owner` — and the demo badge GONE
   once live data answers (see the K01 note below).
4. Proof the token works: open the browser devtools → Application → Cookies
   → `anaya_access_token` exists (httpOnly). Then:
   `curl -H "Authorization: Bearer <token>" http://localhost:5000/catalog/api/brands`
   → 200 (same token the app holds).

## Step 5 — One live business flow (the proof the wiring is real)

With the stack up and signed in as Owner:

1. Owner dashboard: K01 (net sales today) shows the live value once the
   first sale lands (see K01 note). Before any sale it 404s and the page
   shows demo figures with the badge — that is expected v1 behaviour, not
   a failure.
2. Cashier dashboard → open a day session (via the POS API or the
   follow-on POS screen): the Cashier dashboard shows the live opening
   cash (₹5,000 in the demo) and the day's bills/total from the live
   sales list.
3. Stock Keeper dashboard: Colgate / Toor Dal / Amul Milk balances come
   from the live Inventory stock-balances endpoint.

## POS day steps 4–6 + Catalog masters (proven here, 2026-12-04, backend down)

**Close the day (`/app/pos/close-day`, step 6):** day summary (bills, sales
total, cash taken, expected cash), payment mix, closing-cash input with
live variance (over/short/even), 3-item close checklist, closed summary on
success. Expected cash is the service's figure (opening + cash on COMPLETED
sales, capped per sale at its grand total). If no day is open the page says
so and links to Sell. Demo mode computes from the in-memory demo day
(open a demo day in Sell first) — it does not seed the dashboard constants
(₹18,450 / 62 bills) as the demo day.

**Receive stock (`/app/stock/receive`, step 4):** open POs with received
progress → GRN form (arrived/accepted per line, optional batch from ACTIVE
batches; accepted ≤ received ≤ still owed, over-receipt refused) → QC
per line (a failed line rejects everything on it) → post; result states
stock went up with a ledger row per line. No 3-way match here (Finance,
later). No batch creation (existing batches only).

**Check stock (`/app/stock/check`, step 5):** balances per SKU/store
(physical, reserved, allocated, quarantined, ATP) with low rows
highlighted, per-SKU ledger with the ATP working (28 − 5 − 3 − 2 = 18).
Live rows flag only when ATP is 0 (no reorder-level master exists in v1).

**Catalog masters (`/app/catalog`, hub + brands/categories/uoms/skus):**
list + search, create + edit (codes immutable after creation), guarded
delete (in-use → 409, honestly shown). Tax slabs and HSN masters are
read-only reference lists (rates "Not set" where unconfirmed). SKU prices
live in Pricing, not here. Demo carries 3 SKUs, not 12 — only three demo
products are established by name; the other nine are not invented. Variant
groups and SKU UoM conversions have no UI (structure only, RQ-06).

**Till follow-ons (all three closed):** payment reference on every method
(UPI txn id, card auth code, voucher code, credit reference, optional for
cash) shown on the receipt; batch picker on sale lines where batches
exist (batchId survives the offline queue — fixed after the track landed,
see below); ATP check at completion — blocks with the SKU and available
qty named when a line exceeds ATP (Gate G1), and blocks when the stock
read itself fails rather than completing blind. The ATP check runs only at
completion, not when a line is added; no ATP check on offline completion
or sync replay (stock cannot be read without a connection).

Verified here: build 0 errors 27/27 pages; lint clean; tests 144/144 (14
files); dev smoke — all six new routes 307 without a cookie and 200 with
one, each with the demo badge; close-day shows "No day is open" on a fresh
server, check-stock shows the demo balances, catalog hub shows all five
masters. Live proof (with the stack up) is the same as Steps 4–5.

**Fixes applied by Rio during verification (2026-12-04):**
- The till imported a value (`newInvoiceNumber`) from server-only
  `lib/pos-api.ts` into the client component — fixed earlier by moving it
  to client-safe `lib/invoice.ts`.
- `vitest.config.ts` had no `@/` alias, so the close-day test file failed
  to collect — added the alias (mirrors tsconfig).
- Offline drafts dropped the picked batch (`OfflineLineDraft` had no
  batchId) — added it to the draft type, both queue sites in the till,
  and the sync replay (match + re-add). Test fixtures updated.

## POS day steps 2–3 — Sell + Handle a return (proven here, 2026-12-04, backend down)

**Sell (`/app/pos/sell`):** session gate with an inline open-day form (Till 1,
opening cash default ₹5,000 — no separate open-day page), product search by
name, lines with the price read from Pricing at sale time, derived totals
(tax formula implemented, rate 0 in v1), Cash/UPI/Card, complete + receipt,
void with a different approver, bills-today list. Typed client
`lib/pos-api.ts` (19 tests with `lib/pos-totals.test.ts`).

**Handle a return (`/app/pos/return`):** find the bill by invoice number,
create the return with its lines in one call, inspect per line
(RESTOCK/REFURBISH/DISPOSE), then exactly one outcome — restock, refund
(create → approve → process), exchange, or dispose — with the backend
guards shown in plain words. Typed client `lib/returns-api.ts` (13 tests).

Verified here: build 0 errors 19/19 pages; lint clean; tests 43/43; dev
smoke — both routes 307 without a cookie and 200 with one, each showing the
demo badge and its session/bill-lookup step. Live proof (with the stack up)
is the same as Steps 4–5: sign in, open a day, sell a real bill, then return
against it.

**Missing in v1 — deliberately left out, not hidden:**
- Tax rate is now read from the Catalog HSN master: SKU.hsnCode →
  hsn_masters.gst_rate, exact match, unknown/null is 0, never invented
  (`ITaxRateSource` / `CatalogHsnTaxRateSource` in `lib/tax-rates.ts`). Limit:
  the HSN list endpoint has no search, so the lookup lists one page (max
  100) and matches client-side — a rate is missed if there are more than
  100 HSN masters. Real rates arrive when the GST rates are frozen as
  master data (M01); this code does not change then.
- No customer linking — sales are walk-in; Meera Joshi's loyalty needs a
  customer picker on the till.
- VOUCHER and CREDIT are now on the till (VOUCHER takes a code, CREDIT a
  customer reference). All five methods work.
- Barcode scan is now on the till: a scan input (keyboard-wedge friendly)
  resolves the code against SKU barcode first, then sku_code, then name
  search.
- Offline mode is now real: a completed sale with no connection goes to a
  browser outbox (localStorage, idempotency key, `offlineCreated: true`)
  and syncs through the POS offline-sync queue on reconnect, with a queue
  panel (QUEUED / SYNCED / FAILED / CONFLICT) and conflict resolution
  (server wins for masters, the charged price never changes). The demo
  fallback is separate — offline is a queue of real sales.
- Store/till no longer use hardcoded ids: `IStoreDirectory`
  (`lib/store-directory.ts`, config-backed from `config/stores.json`,
  Main Road + Till 1/Till 2) feeds a till picker on the open-day form.
  When the shops/tills master service lands, only this implementation
  is swapped.
- Capture is now on the till: each AUTHORISED UPI/Card payment has a
  Capture action (`PUT /pos/api/sale-payments/<id>/status`). The gateway
  confirmation before capture is a frozen seam — `IPaymentGateway`
  (`lib/payment-gateway.ts`), today `ManualConfirmGateway` (the cashier
  confirms at the terminal); when the payment-gateway provider is frozen,
  its adapter implements the same interface and the till does not change.
  Cash captures directly. Receipt now prints (print button + receipt-only
  print stylesheet).
- Exchange price is now looked up when the replacement is picked (Pricing
  effective price live, demo prices in demo mode) and the difference is
  computed against the returned goods' value — the cashier confirms the
  working before the exchange is created.
- Refund value seam frozen: the cap still uses the caller-declared
  ReturnedValue, defaulted to the value of the goods coming back at the
  prices charged on the original bill (`IRefundValueSource` /
  `BillValueSource` in `lib/refund-value.ts`). Storing the value on the
  return lines needs a DDL change — still Babi's open decision; the seam
  is where the stored value plugs in. No SQL was changed.
- Still open from the deeper audit: no payment reference is captured (UPI
  txn id / card auth code sent as null), no batch selection on sale lines
  (batchId null — batch traceability cannot start from a sale), no
  stock/ATP check before completing a sale, return bill lookup pages
  100/page, max 10 pages (older bills unfindable), till product search
  capped at 20 results, first page only. No Close-the-day screen yet
  (day step 6; backend endpoint exists).
  — CLOSED 2026-12-04: payment reference, batch selection and the ATP
  check are all on the till (see "Till follow-ons" above); return lookup
  and search caps remain. Close the day is built (see above).

## What is demo / placeholder in v1 (not hidden)

- **Demo fallback:** when any live call fails, the dashboards render the
  established demo figures with a visible "Demo data — backend unreachable"
  badge. Figures are only ever the established ones (₹18,450/62 bills,
  ₹23,450, ₹41,200, Toor Dal 6, Amul Milk 41, Colgate ATP 18, WAPE 25) —
  nothing invented. Live cards with no live source in v1 (profit, approvals,
  deliveries, "usual bill") show "—" with a plain reason, never a demo figure.
- **Verify step:** no email service exists — `/verify` is labelled a demo
  step and accepts any 6-digit code.
- **Business details / shop setup:** no backend endpoints exist — both pages
  say nothing is saved yet rather than faking a save.
- **Team invites:** no invite endpoint exists (creating users needs a signed-in
  admin) — the page says so.
- **Search:** the top-bar search focuses with Ctrl/Cmd+K but searches nowhere
  yet (no search API exists). Left-nav links other than Home are marked
  "Soon". The COMPANY switcher is a placeholder (shops page not built yet).
- **K01 404 on a fresh backend:** until the first sale lands, Reporting has
  no K01 value for today, so the Owner dashboard shows demo figures. After
  the first sale it goes live.
- **Sales paging:** day totals now page through the sales list (100/page, max
  10 pages = 1,000 bills/day) — a day above 1,000 bills would undercount.
- **No theme toggle:** light tokens exist via `data-theme="light"` on `<html>`
  but nothing switches it yet. Dark is the default.
- **Token refresh:** the refresh flow exists in `lib/auth.ts` but no
  automatic retry-on-401 is wired into the API client yet — an expired
  access token shows demo figures until you sign in again.

## Known fixes applied during verification (2026-12-04)

- **Route-group URLs were wrong:** the `(app)` group served dashboards at
  `/dashboard/owner`, but login, the shell and the entry pages all link to
  `/app/dashboard/owner` — a successful login would have landed on a 404.
  Fixed by making `app` a literal URL segment (`app/app/...`).
- **Next 16 Cache Components:** `export const dynamic = 'force-dynamic'` is
  rejected under `cacheComponents`. The signup page now reads `?error=`
  inside a `<Suspense>` boundary; the four dashboards `await io()` (from
  `next/cache`) before reading the clock / fetching, wrapped in `<Suspense>`
  with a loading fallback. Dashboards are partial-prerender: shell static,
  figures stream in.
- **Sales undercount:** day totals read only the first 20 sales. Added
  `getAllTodaySales()` (pages, 100/page, cap 10); Owner + Cashier use it.
- **Auth-URL test could not import the builder:** `lib/auth.ts` pulls in
  `next/headers` + `server-only`, which throw in vitest. The pure builders
  moved to `lib/auth-url.ts` (config only); `lib/auth.ts` re-exports them.
  `server-only` is now a real dependency (it was resolved only by Next's
  own build before).

## If anything fails — paste this back to Rio

- The step number above, the exact command, and the full error text.
- `node --version`, `npm --version`, and whether the backend stack was up.
- For a login failure: whether Keycloak's own sign-in page appeared, and
  what `curl http://localhost:8080/realms/anaya/.well-known/openid-configuration`
  returns.
- Do not edit the API shapes to work around a failure first — a fix may
  belong in the backend contracts, so all future screens stay consistent.

## After this passes

The day loop is now complete in the app (open → sell → return → receive →
check → close) and the Catalog masters are in. The next frontend steps are
the remaining 182-screen inventory one module at a time — Procurement
(POs, suppliers, 3-way match), then Warehouse, Orders, Production, Finance
and the rest — each screen following this foundation's pattern: server
component, typed client, live-first with the labelled demo fallback.

## Slice 7 — handheld hub (2026-12-19)

Route `/app/handheld` (nav: Handheld scanning, `pos.handheld.read` —
re-seed permissions + re-login first). On a phone/tablet: wedge or
Bluetooth-HID scanner drives every mode without focus; camera scan
(BarcodeDetector) where the browser supports it, permission denial
falls back with a plain message; price check never starts a bill;
register deducts from the store and shows available qty; count is
blind; receive queues a draft for QC; pick blocks wrong
location/product; dispatch needs the exact scanned manifest; labels
queue and are marked printed only after real printing. Offline:
count/receive/register queue on-device and sync through ingestion.
Live device/camera/printer proof still owed.

## Slice 11 addendum — admin & domain config (2026-12-20)

`/app/admin` (nav: Administration & config / Approvals / Settings &
templates, permission-gated). Verify against live gateway: templates
apply, flag toggle, numbering allocate, approval decide, workflow and
reference-code create, calendar/periods, attribute create, tax preview,
pricing quote explain, stock policy, tenant KPI compute. Backend down =
honest unreachable banner, no demo figures. Partial: org hierarchy,
roles/permissions matrix, invite/user admin, variant/UoM/barcode/
device-master UI.

## Slice 13 addendum — Wave D workbenches (2026-12-20, NOT live-proven)
`/app/planning`, `/app/exceptions`, `/app/reporting`, `/app/production`
(consolidated, permission-gated nav). With the stack running and
permissions re-seeded (95) + re-login: Planning calendar/forecast/
OTB/replenishment, Exceptions approvals inbox + rules + audit verify,
Reporting coverage/KPI compute/schedules, Production capacity/MRP/
routing/subcontract/costing. Backend unreachable shows the honest
banner, never demo figures. Verified here: tsc clean, Vitest 182/182,
ESLint clean on touched files, next build green with the four routes.

## Slice 14 addendum — integration admin + shell waves (2026-12-20, NOT live-proven)

`/app/integration` (health/adapters/systems/webhooks/DLQ replay/
import-export, permission-gated), `/app/search` (Ctrl-K, registry +
entity routing), `/app/onboarding` (resumable checklist; any-code demo
verify removed), `/app/audit` (chain verify + delivery trail). Shell:
registry nav (no "Soon" placeholders), skip link, focus ring, light/
dark + EN/हिंदी toggles persisted, env label from config, error/
loading/not-found boundaries. Offline RETURN capture now requires
source sale id + skuId:qty lines. Verified here: tsc clean, Vitest
188/188, ESLint clean on touched files, next build green. Live proof
owed: pages against running stack, keyboard-only sell/return/receive,
Hindi shop-floor pass, 360/768/desktop layouts.
