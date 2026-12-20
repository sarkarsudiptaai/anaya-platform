# Customer (5011) — Exit Check

Run this on your machine, from a fresh extraction of `anaya-service-template.zip`.
It proves Customer end to end: retail customers, loyalty accounts, points
earn/redeem/expire/adjust, tiers and addresses.

Points are earned through this API by the till — POS passes the points to
earn. There is no earn formula in this service and no consumer on
`PosSaleCompleted`: the DDL carries multipliers on tiers but no earn rule
(points per rupee, tier multiplier), so none was invented. Tier names,
thresholds and multipliers stay TO CONFIRM at Phase 5.

## 0. Prerequisites

- PostgreSQL running. Create the database and run the schema:
  - `createdb anaya_customer`
  - `psql -d anaya_customer -f sql/11_customer.sql` (7 tables, schema `customer`)
- `sql/11_customer.sql` is bundled in this zip (see `sql/README.md`).
- Identity (5001) running with Keycloak, and a platform JWT with
  `customer.read` / `customer.write` — same token flow as
  `IDENTITY_EXIT_CHECK.md`. The OWNER role carries both.
- Start Customer: `docker compose up -d customer-api` (port 5011), or run
  the Api from the project folder:
  `dotnet run --project src/Services/Customer/Anaya.Customer.Api -c Release`
  (run it from the Api project folder so appsettings resolve; port 5011).

## 1. Smoke

- `GET /health` → 200. `GET /health/ready` → 503 without a DB, 200 with one.
- `GET /swagger/v1/swagger.json` → 200. Swagger lists **18 `/api` paths,
  26 operations** across 4 controllers.
- Anonymous `GET /api/customers`, `/api/loyalty-accounts` → 401 (the
  fallback authenticated-user policy). A token with only `customer.read`
  calling `POST /api/customers` → 403.

## 2. Tests

```bash
cd tests/Anaya.Customer.Tests
dotnet test
```

Expect: **169 tests total — 155 unit pass, 14 DB-gated**
(env `CUSTOMER_TEST_CONNECTION`; they skip, not fail, without it).
The DB tests prove the full create → enroll → earn → redeem → tier →
deactivate flow, the unique constraints (customer code, one account per
customer), FK enforcement, the tenant filter, and the inbox exactly-once
write against real Postgres. The Api tests prove the HTTP flows below
against a WebApplicationFactory with auth enforced.

## 3. One customer and loyalty account end to end

Get a token first (see §0), then Swagger: http://localhost:5011/swagger —
POST in this order, copying the `id` out of each response.

1. Customer: `POST /api/customers`
   `{"code":"CUST-1","fullName":"Meera Joshi","phone":"9876543210","email":"meera@example.com","identityKeyType":null}`
   → 201, `status` ACTIVE, `identityKeyType` **PHONE** (a missing value
   defaults to PHONE — D-3, the customer identity key, is formally
   deferred to Phase 5/6 entry; no identity-key scheme was invented).
   Copy `id` as `<customer-id>`.
2. Duplicate customer code → **409**.
3. Tier: `POST /api/loyalty-tiers`
   `{"name":"SILVER","minPoints":100,"multiplier":1.5}` → 201.
   (Tier names/thresholds/multipliers are TO CONFIRM at Phase 5 — this is
   a test value, not a decided programme.)
4. Enrol: `POST /api/loyalty-accounts/<customer-id>/enroll` → 201,
   `pointsBalance` 0; copy `id` as `<account-id>`. No loyalty account is
   created with the customer — enrolment is an explicit call. A second
   enrolment → **409**.
5. Earn: `POST /api/loyalty-accounts/<account-id>/earn`
   `{"points":120,"saleId":"<sale-id>"}` → 200, `pointsBalance` **120**,
   `tier` **SILVER**. (Use a real sale id from the POS check for
   `<sale-id>`; any Guid works for the shape.)
6. Over-redeem: `POST /api/loyalty-accounts/<account-id>/redeem`
   `{"points":200,"saleId":null}` → **400** (the balance never goes below
   zero).
7. Redeem: `POST /api/loyalty-accounts/<account-id>/redeem`
   `{"points":40,"saleId":null}` → 200, `pointsBalance` **80**, `tier`
   null (below the 100-point threshold again).
8. Expire: `POST /api/loyalty-accounts/<account-id>/expire`
   `{"points":30,"saleId":null}` → 200, `pointsBalance` **50**.
   (Expiry is an ADJUST with a negative delta — the DDL has no EXPIRE
   transaction type, so none was invented.)
9. Adjust: `POST /api/loyalty-accounts/<account-id>/adjust`
   `{"pointsDelta":10,"saleId":null}` → 200, `pointsBalance` **60**.
10. The ledger: `GET /api/loyalty-accounts/<account-id>/transactions` →
    `total` **4** — EARN, REDEEM, ADJUST (the expiry), ADJUST. Every
    points change writes its transaction row in the same unit of work as
    the balance change, so balance and history can never disagree.
    Transactions are append-only and never edited.
11. Deactivate: `POST /api/customers/<customer-id>/deactivate` → 200,
    `status` INACTIVE. Earning on an INACTIVE customer → **400**.
12. `POST /api/customers/<customer-id>/activate` → 200, `status` ACTIVE.

## 4. Addresses and delete guards

1. `POST /api/customer-addresses`
   `{"customerId":"<customer-id>","type":"HOME","addressJson":"{...}"}` →
   201; copy `id` as `<home-id>`. (The address JSON document's shape is
   the caller's contract — this service never parses it.)
2. A second address, type WORK → 201; copy `id` as `<work-id>`.
3. `POST /api/customer-addresses/<work-id>/set-default` → 200. Exactly
   one default per customer — setting a new default clears the old one in
   the same unit of work: `GET /api/customer-addresses/<home-id>` →
   `isDefault` false.
4. `PUT /api/customer-addresses/<home-id>` → 200.
   `DELETE /api/customer-addresses/<home-id>` → 204; GET it → **404**.
5. Deleting the customer while the loyalty account or any address exists:
   `DELETE /api/customers/<customer-id>` → **409**. Deactivation is the
   normal way to retire a customer with history.

## 5. Verify in the database (the proof)

```sql
-- the customer and its account
SELECT code, full_name, status, identity_key_type FROM customer.customers;
SELECT points_balance, tier FROM customer.loyalty_accounts;
SELECT name, min_points, multiplier FROM customer.loyalty_tiers;
SELECT txn_type, points_delta, balance_after FROM customer.loyalty_transactions ORDER BY created_at;
SELECT type, is_default FROM customer.customer_addresses;
-- the outbox events were written in the same transactions, then published
SELECT event_type, aggregate_id, status, published_at FROM customer.outbox_events
 ORDER BY occurred_at DESC;
```

Expect: one ACTIVE customer (Meera Joshi, PHONE), one account with balance
60 and no tier, one SILVER tier (min 100, ×1.5), four transactions
(EARN +120, REDEEM −40, ADJUST −30 expiry, ADJUST +10) with
`balance_after` 120 / 80 / 50 / 60. Outbox shows `CustomerCreated`,
`LoyaltyAccountCreated`, `LoyaltyPointsEarned`, `LoyaltyPointsRedeemed`,
`LoyaltyPointsAdjusted` (twice — expiry and adjust), and
`LoyaltyTierChanged` (twice — up to SILVER on earn, back to none on
redeem) — each with the real aggregate id. `status = PUBLISHED` within
~5 seconds if RabbitMQ is up (the relay polls every 5s); `PENDING` if no
broker is running. The `inbox_events` table exists but stays empty:
Customer publishes only and consumes nothing.

## 6. Notes and limits

- **Loyalty posting:** every points change mutates the balance and writes
  its transaction row in the same unit of work. The customer must be
  ACTIVE; the balance never goes below zero (redeem/adjust/expire beyond
  it → 400).
- **Signed deltas:** EARN positive, REDEEM negative, ADJUST either (never
  zero).
- **Tiers:** after every points change the tier is recomputed by the one
  rule the DDL implies — the tier with the greatest `min_points` not
  exceeding the balance, or none. A change emits `LoyaltyTierChanged`.
  Changing a threshold does not retroactively re-tier accounts.
- **No consumers, by design:** points are earned through this API by the
  till/POS, which passes the points to earn. A `PosSaleCompleted`
  consumer would need the earn rule the DDL does not specify — none was
  invented. `IInboxStore` exists anyway for the first consumer.
- **Meera Joshi's 1240 points:** the retail demo baseline (v3) is 1240
  points. This service starts a fresh account at 0 — the 1240 is demo
  history, not a value this service seeds. If the demo baseline should be
  seeded, that is a data decision, not a code one.
- **Tests:** 169 total (155 unit + 14 DB-gated, env
  `CUSTOMER_TEST_CONNECTION`). `dotnet test` cannot run in this VM (the
  sandbox redirects .NET localhost TCP, so vstest's testhost never
  connects) — run it on your machine. The 14 DB-gated tests skip, not
  fail, without the connection string.
- **Not verified here:** DB-backed behaviour, authenticated calls, and
  outbox publish — no Postgres/RabbitMQ/Keycloak in this VM. This check is
  the place they are proven.
- **Docker:** `customer-api` is in `docker-compose.yml` (port 5011,
  database `anaya_customer` on the shared `postgres` container).
- **Name collision (builder note):** the entity `Customer` collides with
  the namespace `Anaya.Customer` (CS0118) — qualified as `Domain.Customer`
  everywhere outside the Domain project. Same lesson as Warehouse's
  `Warehouse`/`Anaya.Warehouse` collision and POS's `Void`/`System.Void`.

## 7. Slice 10 Part A addendum (2026-12-20) — phone-first identity + loyalty core

D-3 FROZEN by Babi: PHONE-FIRST identity, normalised mobile is the key.
Run after §1–§5 still pass (note: expiry is now an `EXPIRE` transaction +
`LoyaltyPointsExpired`, not ADJUST — §5 expectations for the old expiry
row superseded). Prerequisites: Slice 10 DDL block applied (all copies of
`sql/11_customer.sql` identical; on an existing DB run the dedupe report
and merge duplicates BEFORE the unique index builds), Identity re-seeded
(catalog 80) + re-login, Customer + POS + Returns + RabbitMQ up.

1. **Quick-create + duplicate:** `POST /api/customers/quick-create`
   `{"phone":"+91 98765 43210","fullName":"Meera","marketingConsent":true}`
   → 201, phone stored `9876543210`. Repeat with `09876543210` → 409
   naming the existing id. `GET /api/customers/lookup?phone=919876543210`
   → same customer. Invalid phone (`12345`) → 400.
2. **Earn:** complete a POS sale with that `customerId`, grand total
   ₹10,000 → within seconds balance +100 (default 1pt/₹100), one EARN
   txn with `earn_base_amount`, one open lot expiring +12 months,
   `last_purchase_at` set. Redeliver the event (or restart relay) →
   balance unchanged (inbox). Walk-in sale (no customer) → no earn.
3. **Redeem + idempotency:** `POST /api/loyalty-accounts/{id}/redeem`
   `{"points":30,"saleId":"<sale>","idempotencyKey":"t1"}` twice → balance
   drops once. Redeem more than balance → 400.
4. **Void:** void the sale in POS → earn clawed back (shortfall becomes
   `points_debt`, audited), redeemed 30 restored, coupon/udhaar linked
   to the sale restored/reversed. Balance never negative.
5. **Refund clawback:** new sale ₹10,000 (earn 100), return + refund
   ₹2,500 → clawback 25, balance 75.
6. **Merge:** quick-create a second row for the same person (different
   number), earn points on both, `POST /api/customers/{loser}/merge`
   with a different approver id + reason (same approver → 400) →
   survivor balance = sum, loser `MERGED` with pointer, addresses/
   coupons/udhaar moved, `CustomerMerged` in outbox.
7. **Consent + campaign:** opt the customer out
   (`POST /api/customers/{id}/consent {"marketingConsent":false}`),
   create segment (minPoints 1) + campaign, activate, issue → opted-out
   customer gets no coupon. Opt back in, re-issue → one coupon.
   `POST /api/coupons/validate` + `/redeem` at the till amounts →
   discount computed server-side; second redeem → 400 (single-use).
8. **Udhaar:** `PUT /api/customers/{id}/credit/limit {"creditLimit":3000}`
   (manager), debit 2000 (cashier) ok, debit 1001 → 400 over limit,
   `GET .../credit/ageing` buckets the open debit, repay 2000 → due 0.
   Debit for a customer with no limit → 400 (fail-closed).
9. **Expiry + liability:** backdate a lot's `expires_at` in SQL,
   `POST /api/loyalty-accounts/expire-due` (manager) → points expired,
   `GET /api/loyalty-accounts/liability` outstanding × ₹0.25,
   `LoyaltyLiabilityReported` in outbox.
10. **Privacy:** `GET /api/customers/{id}/export` (manager) → full JSON,
    audit row written. Erase with udhaar outstanding → 409. Settle, then
    `POST /api/customers/{id}/erase` (approver ≠ actor + reason) → name
    `ERASED`, phone null, points forfeited via EXPIRE row, ledger rows
    remain; quick-create the same number again → new customer 201.
11. **DB proof:**
    ```sql
    SELECT code, phone, status, marketing_consent, merged_into_customer_id
      FROM customer.customers;
    SELECT points_balance, points_debt, tier FROM customer.loyalty_accounts;
    SELECT txn_type, points_delta, balance_after, idempotency_key
      FROM customer.loyalty_transactions ORDER BY created_at;
    SELECT remaining_points, expires_at FROM customer.loyalty_points_lots;
    SELECT code, status, discount_amount FROM customer.coupons;
    SELECT credit_limit, balance_due FROM customer.customer_credit_accounts;
    SELECT action, actor_id, approver_id FROM customer.customer_audit_log;
    SELECT event_type, status FROM customer.outbox_events ORDER BY occurred_at DESC;
    SELECT event_id, status FROM customer.inbox_events;
    ```
    Expect inbox rows for the sale/void/refund events (consumers live),
    no duplicate earn on redelivery, and the partial unique index
    `uq_customers_tenant_phone_live` present.

## 8. Slice 10 Part B addendum (2026-12-20) — till summary, pack snapshots, refund legs

Prerequisites: §7 live; POS Part B DDL + permission re-seed done
(POS_EXIT_CHECK Part B addendum).

1. **Till summary:** `GET /api/customers/till-summary?phone=+91…`
   returns customer + loyalty (balance/tier/debt) + point value +
   credit (limit/due/available) in one call; unknown phone → 404;
   merged customer's phone/id resolves to the survivor.
   `GET /api/customers/{id}/till-summary` same by id.
2. **Lists:** `GET /api/customer-segments`, `GET /api/campaigns`,
   `GET /api/coupons?customerId=&status=` return paged rows;
   campaign/segment lists need `customer.campaign.manage`.
3. **Pack snapshot events:** update/activate/deactivate a customer →
   `CustomerUpdated` on the bus; merge → `CustomerMerged` +
   survivor `CustomerTillSnapshotChanged`; republish
   (`POST /api/customers/till-sync/republish`, `customer.write`)
   emits one snapshot per active customer + tombstones for
   merged/erased, counts in the response. POS pack reflects all of
   it (POS addendum step 5).
4. **Attach-after earn:** `PosSaleCustomerAttached` earns exactly
   once under its own inbox key — a prior walk-in
   `PosSaleCompleted` for the same sale does not block it, and
   redelivery is a no-op.
5. **Coupon replay:** redeem a coupon against sale S, redeem again
   with the same sale id → success replay, still single-use;
   different sale id → refused.
6. **Refund to udhaar/points:** return with identified customer,
   refund method `UDHAAR` → udhaar repaid FIFO capped at balance
   due, `CustomerCreditRepaid` emitted; repeat with no balance due
   → consumer refuses (no invented credit). Method `POINTS` →
   points credited at `floor(amount / point value)`. Earn clawback
   still applies. Unknown customer on either → fails closed.
7. **Deferred, plainly:** gift cards and loyalty liability posting
   are Finance Slice 12; coupon stacking is Slice 11 (S-E9.7);
   notifications remain placeholder intent, nothing sent.
