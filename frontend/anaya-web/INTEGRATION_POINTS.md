# Anaya — Frozen Integration Points

Frozen 2026-12-04. A frozen integration point is an interface plus a
working implementation that the app calls today. When the service provider
(or master data) behind it is decided, only the implementation is swapped —
the screens that call it do not change. Nothing here calls a real external
provider yet, and no vendor capability is claimed.

## Frontend (`frontend/anaya-web/`)

### 1. Payment gateway — `IPaymentGateway` (`lib/payment-gateway.ts`)
- **What it does:** confirms a capture with the payment provider before the
  till marks a UPI/Card payment CAPTURED
  (`PUT /pos/api/sale-payments/<id>/status {"status":"CAPTURED"}`, POS 5008).
- **Today:** `ManualConfirmGateway` — the cashier confirms at the card/UPI
  terminal; no provider is contacted. Cash captures directly, no gateway.
- **Fills it:** the payment-gateway provider, once frozen. Its adapter
  implements `IPaymentGateway` (`confirmCapture({ paymentId, saleId,
  method, amount, reference })`) and `getPaymentGateway()` returns it.
- **Note:** no payment reference is captured yet (UPI txn id / card auth
  code is sent as null). The adapter is where the reference comes from.

### 2. Store directory — `IStoreDirectory` (`lib/store-directory.ts`)
- **What it does:** lists stores and tills for the open-day form
  (`getStores()`, `getTills(storeId)`, `getDefaultStore()`,
  `getDefaultTill(storeId)`).
- **Today:** `ConfigStoreDirectory` — reads `config/stores.json`
  (Main Road + Till 1 / Till 2), overridable with
  `ANAYA_STORE_CONFIG_PATH`. No ids are hardcoded in code any more.
- **Fills it:** the shops/tills master service, once it exists. Only this
  implementation is swapped.

### 3. Refund value — `IRefundValueSource` (`lib/refund-value.ts`)
- **What it does:** gives the value of the goods coming back, which the
  refund cap is enforced against (caller-declared `ReturnedValue` per
  refund, cumulative across non-FAILED refunds).
- **Today:** `BillValueSource` — value from the original bill, per returned
  line at the unit price charged. The return screen shows
  "Value source: Original bill".
- **Fills it:** a `StoredValueSource` reading a stored value on the return
  lines — which needs a DDL change that is still Babi's open decision.
  No SQL was changed to freeze this seam.

### 4. GST rate — `ITaxRateSource` (`lib/tax-rates.ts`) — implemented, not frozen
- **What it does:** gives the GST rate for a SKU at sale time.
- **Today:** `CatalogHsnTaxRateSource` — SKU.hsnCode → hsn_masters.gst_rate
  (Catalog 5002), exact match, unknown/null is 0, never invented.
- **Limit:** the HSN list endpoint has no search, so the lookup lists one
  page (max 100) and matches client-side. Real rates arrive when the GST
  rates are frozen as master data (M01); this code does not change then.

## Backend (Integration service 5017 — placeholders by Babi's decision)

The seven external points are interfaces + config only; vendors are
configurable and none is invented. From the Integration service design:
payment gateway, marketplace/OMS, logistics/courier, e-invoice/e-way,
bank, SSO/identity, import/export. `IWebhookDispatcher` is the swappable
seam for outbound webhooks; the log-only default records the would-be
dispatch and makes no live HTTP call. Internal RabbitMQ outbox/inbox legs
are real and proven by the service exit checks; they are not placeholders.

## Rules for filling a frozen point

1. The new implementation honours the existing interface — no screen or
   handler changes to call it.
2. The provider's real behaviour (not its marketing) is what gets recorded
   in this file when it lands.
3. Secrets are references only (e.g. vault path), never raw values — the
   same rule the Integration service already follows.
