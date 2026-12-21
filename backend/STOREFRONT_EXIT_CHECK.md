# Storefront backend exit check — C6 gaps G2–G5 (built 2026-12-21)

Additive backend for the e-commerce storefront, approved by Babi
2026-12-21. No existing endpoint changed; staff routes still require the
platform JWT everywhere. G1/G6/G7/G8/G9 are **not** in this slice — in
particular **G8 gateway rate limiting is not implemented**: protection on
the public surface is bounded inputs (pageSize ≤ 50, skuIds ≤ 50,
q ≤ 200 chars) plus OTP cooldown/attempt/hourly limits. Put a
reverse-proxy/WAF rate limit in front before public launch.

## What was added

| Surface | Route (via Gateway :5000) | Auth |
|---|---|---|
| G2 | `GET /catalog/api/storefront/categories?tenantId=` | public |
| G2 | `GET /catalog/api/storefront/products?tenantId=&storeId=&categoryId=&q=&page=&pageSize=` | public |
| G2 | `GET /catalog/api/storefront/products/{id}?tenantId=&storeId=` | public |
| G2 | `GET /pricing/api/storefront/prices?tenantId=&storeId=&skuIds=id,id` | public |
| G2 | `GET /inventory/api/storefront/availability?tenantId=&storeId=&skuIds=` | public |
| G3/G4 | `POST /customer/api/storefront/auth/otp/request` `{tenantId, phone}` | public |
| G3/G4 | `POST /customer/api/storefront/auth/otp/verify` `{tenantId, phone, code}` | public |
| G4 | `POST /customer/api/storefront/auth/refresh` `{refreshToken}` | refresh token |
| G4 | `POST /customer/api/storefront/auth/logout` `{refreshToken}` → 204 | refresh token |
| G5 | `GET /customer/api/storefront/me`, `/me/loyalty`, `GET/POST /me/addresses`, `PUT/DELETE /me/addresses/{id}` | customer JWT |
| G5 | `GET /orders/api/storefront/me/orders`, `/me/orders/{id}`, `/me/orders/{id}/tracking` | customer JWT |

Gateway: five anonymous narrow routes (`/<service>/api/storefront/**`)
inserted **before** the general authenticated routes; nothing else
weakened. Public GETs send `Cache-Control: public, max-age=60,
stale-while-revalidate=300`. Tenant/store are explicit GUID query
parameters, validated, tenant override set explicitly — staff claims are
never trusted on public reads.

Customer JWT: HS256, issuer `anaya-customer`, audience
`anaya-storefront`, claims `sub`/`customer_id`, `tenant_id`, `phone`,
`token_type=customer`, 15-minute expiry. A staff JWT is rejected on
customer routes; a customer JWT does not work on staff routes. Refresh
tokens are opaque, hash-only in DB, rotated on every use, 30-day expiry;
reusing a revoked token revokes the whole family.

OTP: Indian mobile normalised (phone-first identity, D-3), 6-digit code
stored only as salted SHA-256 hash, 5-minute expiry, max 5 attempts,
60-second resend cooldown, max 5 challenges/hour per tenant+phone,
new request supersedes the old challenge. **SMS is a placeholder**
(`NOT_CONFIGURED`, no vendor named or called): with no provider frozen
and dev codes not allowed, `otp/request` answers **503** problem with
`code: "NOT_CONFIGURED"` and creates **no** challenge row (nothing leaks
about whether the phone is a known customer). `devCode` is returned
only when the service runs in **Development** AND
`StorefrontOtp:AllowDevCode=true` is set explicitly; the code is never
logged.

## Config (environment)

```powershell
# Customer + Orders (same value both; >= 32 chars; never commit a real key)
$env:StorefrontJwt__SigningKey = "<secret from your store>"
# Local dev OTP only (Customer, Development environment):
$env:StorefrontOtp__AllowDevCode = "true"
# SMS stays unconfigured until a vendor is frozen:
# $env:StorefrontOtp__SmsProvider = ""   # placeholder, nothing is sent
```

`appsettings.Development.json` in Customer/Orders carries a DEV ONLY
placeholder key so localhost works; `AllowDevCode` stays false until you
set it. Missing/short key does **not** stop either service — only the
storefront customer surface answers 503 `NOT_CONFIGURED`.

## Database

Re-run the appended C6 block at the end of `sql/11_customer.sql`
(idempotent `CREATE TABLE IF NOT EXISTS` + indexes) against
`anaya_customer`, or re-run the whole file — the block is safe either
way. New tables: `customer.storefront_otp_challenges`,
`customer.storefront_refresh_sessions`. No other schema change
(addresses reuse `customer_addresses`; structured fields live in its
jsonb document).

## Curl sequence (Gateway on :5000, stack running)

Replace `$TENANT` / `$STORE` with your tenant/store GUIDs.

```bash
GW=http://localhost:5000
# 1. Public reads (no token)
curl "$GW/catalog/api/storefront/categories?tenantId=$TENANT"
curl "$GW/catalog/api/storefront/products?tenantId=$TENANT&storeId=$STORE&page=1&pageSize=24"
curl "$GW/pricing/api/storefront/prices?tenantId=$TENANT&storeId=$STORE&skuIds=$SKU1,$SKU2"
curl "$GW/inventory/api/storefront/availability?tenantId=$TENANT&storeId=$STORE&skuIds=$SKU1,$SKU2"

# 2. OTP (dev: Customer in Development + StorefrontOtp__AllowDevCode=true)
curl -X POST "$GW/customer/api/storefront/auth/otp/request" -H 'Content-Type: application/json' \
  -d "{\"tenantId\":\"$TENANT\",\"phone\":\"9876543210\"}"
# -> {requestId, expiresInSeconds:300, deliveryStatus:"DEV", devCode:"123456"}
curl -X POST "$GW/customer/api/storefront/auth/otp/verify" -H 'Content-Type: application/json' \
  -d "{\"tenantId\":\"$TENANT\",\"phone\":\"9876543210\",\"code\":\"$DEVCODE\"}"
# -> {accessToken, refreshToken, expiresInSeconds:900, customer:{id,phone,fullName}}
TOKEN=<accessToken>; REFRESH=<refreshToken>

# 3. Own data
curl "$GW/customer/api/storefront/me" -H "Authorization: Bearer $TOKEN"
curl "$GW/customer/api/storefront/me/loyalty" -H "Authorization: Bearer $TOKEN"
curl -X POST "$GW/customer/api/storefront/me/addresses" -H "Authorization: Bearer $TOKEN" \
  -H 'Content-Type: application/json' \
  -d '{"label":"Home","fullName":"Test User","phone":"9876543210","line1":"1 Main Road","line2":null,"city":"Kolkata","state":"West Bengal","pincode":"700001","isDefault":true}'
curl "$GW/customer/api/storefront/me/addresses" -H "Authorization: Bearer $TOKEN"
curl "$GW/orders/api/storefront/me/orders?page=1&pageSize=24" -H "Authorization: Bearer $TOKEN"
curl "$GW/orders/api/storefront/me/orders/$ORDER_ID" -H "Authorization: Bearer $TOKEN"
curl "$GW/orders/api/storefront/me/orders/$ORDER_ID/tracking" -H "Authorization: Bearer $TOKEN"

# 4. Refresh (rotates) + logout
curl -X POST "$GW/customer/api/storefront/auth/refresh" -H 'Content-Type: application/json' \
  -d "{\"refreshToken\":\"$REFRESH\"}"
curl -X POST "$GW/customer/api/storefront/auth/logout" -H 'Content-Type: application/json' \
  -d "{\"refreshToken\":\"$NEW_REFRESH\"}"   # -> 204
```

## Security checks (all must hold)

1. **Staff token rejected**: `GET /customer/api/storefront/me` and
   `GET /orders/api/storefront/me/orders` with a staff (Identity) JWT →
   **401**. Same with no token → 401.
2. **Customer token rejected on staff routes**: e.g.
   `GET /catalog/api/skus` with the customer token → 401 at the Gateway.
3. **Other customer = 404**: customer B's token on customer A's
   `me/addresses/{id}` (PUT/DELETE) and `me/orders/{id}` (+tracking) →
   **404**, never 403.
4. **NOT_CONFIGURED**: with `AllowDevCode` off (or non-Development),
   `otp/request` → **503** with `code: "NOT_CONFIGURED"`, no `devCode`,
   and no new row in `storefront_otp_challenges`.
5. **OTP abuse**: second `otp/request` within 60 s → **429**; 5 wrong
   codes lock the challenge (correct code then also fails); code after
   5 minutes fails; 6th request within an hour → 429.
6. **Refresh reuse**: refresh once (rotates), then present the *old*
   refresh token again → 401 and the new token also stops working
   (family revoked).
7. **Public bounds**: `pageSize=500` is clamped to 50; 51 `skuIds` →
   400; missing/empty `tenantId`/`storeId` → 400; product/price/
   availability responses contain no cost, HSN, tenant or
   physical/reserved fields. SKU with no price → `price: null`
   (never invented); `taxRatePercent: null` (Pricing owns no tax rate),
   `priceIncludesTax: true` (adopted tax-inclusive selling price rule).

## Known data limits (honest, as data allows)

- Category `sortOrder` is 0 for all (no column today); ordered by name.
- Product `description` is null (SKU has no description column);
  `imageUrl` from SKU media when present, else null.
- Store assortment does not filter catalog reads (assortment lives in
  the POS master pack, not Catalog); listed = active + lifecycle ACTIVE.
  `storeId` is validated and used for price/availability.
- Order line `name` is null (no name snapshot on order lines; join by
  `skuId` from the catalog read path).
- Tracking events are derived from existing timestamps (placed /
  dispatched / delivered / last status update); no event-history table.
- Loyalty `expiringPoints`/`expiringOn` = points in lots expiring on the
  earliest expiry date; no loyalty account → zeros/nulls.
- Checkout/order placement, slots/charges quote, COD and payment are
  **not** in G2–G5 as frozen here — read + identity + own-data only.

---

# C7 — COD checkout (built 2026-12-21, Babi approved)

Additive only: no existing endpoint changed. All routes below are
customer-JWT gated (staff token → 401) and pinned to that customer +
token tenant; a body/query `tenantId` that differs from the token
tenant is rejected `422 TENANT_MISMATCH`, never trusted. Gateway needs
no new route: the existing anonymous narrow
`/orders/api/storefront/**` (and `/catalog/api/storefront/**`) routes
already cover them; services validate the customer token.

| Route (via Gateway :5000) | Purpose |
|---|---|
| `POST /orders/api/storefront/checkout` | Place COD order → **201** (200 on idempotent replay) |
| `POST /orders/api/storefront/checkout/quote` | Totals + availability, reserves nothing |
| `GET /orders/api/storefront/delivery-slots?tenantId&storeId&pincode&date` | Slots + serviceable + charge rule (**public**, pre-login pincode check; tenant pinned from query) |
| `POST /orders/api/storefront/orders/{id}/cancel` | Own pre-dispatch cancel (idempotent) |
| `POST /orders/api/storefront/orders/{id}/reorder` | Current prices/ATP for a past order; places nothing |
| `GET /catalog/api/storefront/tax-rates?tenantId&skuIds=` | Public C7 tax authority read (listed/HSN/GST; unknown = null) |

## Contract as implemented

Request (checkout; quote = same minus `idempotencyKey`):

```json
{ "tenantId": "…", "storeId": "…", "idempotencyKey": "client-uuid",
  "lines": [{ "skuId": "…", "quantity": 2 }],
  "addressId": "…",            // OR "address": {fullName, phone, line1, line2?, city, state?, pincode}
  "deliverySlotId": "…",       // OR "slotStart": "2026-12-22T10:00:00Z"
  "pincode": "700001", "paymentMethod": "COD",
  "loyaltyPointsToRedeem": 0 }
```

The client sends **no prices or totals** — there is no field for them.
Unit price = Pricing effective price, GST/HSN/listed = Catalog
tax-rates, ATP = Inventory availability, resolved server-to-server
(`StorefrontCheckout:*BaseUrl`, localhost ports by default, compose
DNS via env). Saved `addressId` resolves by forwarding the customer's
own token to Customer `/me/addresses`. Duplicate SKUs merge; ≤50
lines. Selling prices are tax-inclusive: `subtotal` is the
tax-inclusive goods total, `taxTotal` the GST inside it,
`deliveryCharge` includes the COD fee (also returned as `codFee`),
`grandTotal = subtotal + deliveryCharge`, `loyaltyDiscount` is 0.

201 response: `{orderId, orderNumber ("SF-…"), status:"CONFIRMED",
lines:[{skuId, quantity, unitPrice, taxPercent, lineTotal, taxAmount}],
subtotal, taxTotal, deliveryCharge, codFee, loyaltyDiscount,
grandTotal, currency:"INR", deliverySlot:{id, date, startTime,
endTime, capacity, bookedCount, remaining, available, label},
paymentMethod:"COD", placedAt, idempotentReplay}`. The order is
created CONFIRMED with the slot booked and the existing
`OrderConfirmed` event emitted (Inventory L3 reservation leg).
Idempotency: same key + same customer returns the original order
(200, `idempotentReplay:true`), no second order/booking/reservation —
even if stock has since gone. Same key from another customer is a
different order. Replay with a different payload still returns the
original (standard idempotency semantics).

Quote response: same totals/lines/slot plus `{available, serviceable,
slotAvailable, lineErrors}` with **200** when the cart is priceable —
insufficient ATP / unserviceable / slot-full come back as
`available:false` + lineErrors, reserving nothing. Unpriceable lines
(no price/tax, unlisted) are 422 in both quote and checkout.

Errors: `{code, message, lineErrors:[{skuId, code, message,
availableQty}]}`. Checkout: **409** `INSUFFICIENT_STOCK` / `SLOT_FULL`;
**422** `UNSERVICEABLE_PINCODE`, `LINE_ERRORS` (per-line
`SKU_NOT_AVAILABLE`/`PRICE_UNAVAILABLE`/`TAX_UNAVAILABLE`/
`TAX_CESS_UNSUPPORTED`), `LOYALTY_REDEEM_DEFERRED`,
`PAYMENT_METHOD_UNSUPPORTED` (only COD; online payment stays
NOT_CONFIGURED behind the vendor freeze), `ADDRESS_*`, `SLOT_*`,
`PINCODE_MISMATCH`, `TENANT_MISMATCH`, `DELIVERY_CHARGE_NOT_CONFIGURED`
(no active charge rule — never silent ₹0 delivery; a ₹0 rule is the
explicit free path), `IDEMPOTENCY_KEY_REQUIRED`; **503**
`AUTHORITY_UNAVAILABLE` (Catalog/Pricing/Inventory/Customer
unreachable — no price/tax/ATP is ever guessed). No partial order is
created on any error. Delivery charge = first active
`delivery_charge_rules` row (Slice 9 rule: flat, free-above, COD fee);
the slots endpoint reports flat+COD and `freeAboveAmount` — quote is
the authority for the final charge.

Cancel: own order in DRAFT/CONFIRMED/ALLOCATED/PARTIALLY_ALLOCATED →
`{orderId, orderNumber, status:"CANCELLED"}`, slot seat released,
existing `OrderCancelled` event releases the Inventory reservation
(L4). Already-cancelled replays 200 with no second release. Picked or
later → **409** `ORDER_NOT_CANCELLABLE`; another customer's order →
**404**. Reorder: `{sourceOrderId, storeId, lines:[{skuId, quantity,
unitPrice, taxPercent, lineTotal, availableQty, available}], subtotal,
taxTotal, currency, allAvailable, lineErrors}` at today's
prices/ATP; places no order.

**Loyalty redeem is deferred, explicitly**: `loyaltyPointsToRedeem > 0`
→ 422 `LOYALTY_REDEEM_DEFERRED`, nothing redeemed, no order. The
existing redeem contract is staff/POS-sale only (permission
`customer.loyalty.redeem`, sale-bound, void-reversal via POS events);
there is no order-atomic redeem/cancel-reversal for storefront orders,
so C7 does not fake one. Earn-on-delivery is likewise not wired here.

## Setup / database

- Re-run the appended C7 block at the end of `sql/09_orders.sql`
  against `anaya_orders` (indexes only, idempotent; no new tables).
- Masters that must exist before checkout can succeed (staff APIs):
  a serviceable area for the pincode+store, an active delivery charge
  rule, delivery slots for the store/date, published prices, HSN/GST
  on SKUs, stock (ATP) at the store. The `STOREFRONT` channel is
  created automatically on first checkout (code configurable via
  `StorefrontCheckout:ChannelCode`; note `channels.code` is globally
  unique in the DDL, so a second tenant needs a distinct configured
  code or a seeded channel — a collision answers 409, no order).
- Slot booking is concurrency-guarded (Version token on
  `delivery_slots`): two checkouts racing for the last seat — one
  commits, the other gets 409 `SLOT_FULL`, no partial order.
- Honest limit: ATP is checked synchronously at checkout, but the
  stock reservation is the existing async `OrderConfirmed` leg. Two
  simultaneous checkouts for the last unit can both pass the ATP check;
  the second reservation then fails in Inventory and needs staff
  handling (cancel/refund is COD, so no money moves). Closing that
  window needs a synchronous Inventory reserve API — not built here.

## Curl sequence (after the C6 OTP login above)

```bash
GW=http://localhost:5000
curl "$GW/orders/api/storefront/delivery-slots?tenantId=$TENANT&storeId=$STORE&pincode=700001&date=2026-12-22" \
  -H "Authorization: Bearer $TOKEN"
curl -X POST "$GW/orders/api/storefront/checkout/quote" \
  -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d "{\"tenantId\":\"$TENANT\",\"storeId\":\"$STORE\",\"lines\":[{\"skuId\":\"$SKU1\",\"quantity\":2}],\"addressId\":\"$ADDRESS_ID\",\"deliverySlotId\":\"$SLOT_ID\",\"pincode\":\"700001\",\"paymentMethod\":\"COD\"}"
curl -X POST "$GW/orders/api/storefront/checkout" \
  -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' \
  -d "{\"tenantId\":\"$TENANT\",\"storeId\":\"$STORE\",\"idempotencyKey\":\"$KEY\",\"lines\":[{\"skuId\":\"$SKU1\",\"quantity\":2}],\"addressId\":\"$ADDRESS_ID\",\"deliverySlotId\":\"$SLOT_ID\",\"pincode\":\"700001\",\"paymentMethod\":\"COD\"}"
# repeat the same checkout call -> 200, same orderId, idempotentReplay:true
curl -X POST "$GW/orders/api/storefront/orders/$ORDER_ID/reorder" -H "Authorization: Bearer $TOKEN"
curl -X POST "$GW/orders/api/storefront/orders/$ORDER_ID/cancel"  -H "Authorization: Bearer $TOKEN"
```

## C7 security / behaviour checks

1. Staff JWT or no token on checkout/quote/cancel/reorder → 401
   (delivery-slots and tax-rates are public reads). Body `tenantId`
   different from the token tenant → 422 `TENANT_MISMATCH`.
2. Quantity above ATP → 409 with `availableQty`, and **no** order row,
   slot booking or outbox event is created.
3. Full slot → 409 `SLOT_FULL`; unserviceable pincode → 422; both
   no-order. Quote for the same inputs → 200 `available:false`.
4. `loyaltyPointsToRedeem: 100` → 422 `LOYALTY_REDEEM_DEFERRED`;
   `paymentMethod: "UPI"` → 422 `PAYMENT_METHOD_UNSUPPORTED`.
5. Cancel after dispatch → 409; cancel another customer's order → 404;
   cancel twice → second is 200, reservation released once.
6. Client-sent prices/totals in the body are ignored (no such fields);
   totals always match Pricing/Catalog/charge-rule authority.
