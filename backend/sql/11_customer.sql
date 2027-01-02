-- ============================================================================
-- Anaya Platform — Customer microservice
-- Service : customer
-- Module  : Customer & Loyalty (D2 module 11)
-- Database: anaya_customer  (database name noted here only; create it separately)
-- Source  : D5 Data Model, D9 Traceability (RQ-03 customer identity — D-3),
--           M01 freeze (Option B: customer master freezes in Phase 5,
--           structure only now), Phase 1 PlantUML
-- Ginesys: Unknown — to verify
-- Notes   : PostgreSQL 16. DDL only, no seed data. Cross-service references are
--           plain uuid columns with no FK across services (see comments).
--           D-3 FROZEN by Babi 2026-12-20 (Slice 10 Part A): PHONE-FIRST
--           identity — normalised mobile is the identity key, unique per
--           tenant among live customers. See the Slice 10 block at the end.
-- ============================================================================

CREATE SCHEMA IF NOT EXISTS customer;
SET search_path TO customer;

-- ----------------------------------------------------------------------------
-- Customers: one row per customer. Prototype demo names are NOT seeded here.
-- -- TO CONFIRM: customer names (M01: customer master freezes in Phase 5).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS customers (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    code            text NOT NULL,
    full_name       text NOT NULL, -- TO CONFIRM: customer names at Phase 5 freeze
    phone           text,
    email           text,
    identity_key_type text NOT NULL DEFAULT 'PHONE', -- D-3 frozen PHONE (2026-12-20)
    status          text NOT NULL CHECK (status IN ('ACTIVE', 'INACTIVE')),
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE customers IS 'One customer, identified by normalised mobile (D-3 phone-first, frozen 2026-12-20).';

CREATE INDEX IF NOT EXISTS idx_customers_tenant ON customers (tenant_id);
CREATE INDEX IF NOT EXISTS idx_customers_phone ON customers (phone);
CREATE INDEX IF NOT EXISTS idx_customers_email ON customers (email);
CREATE INDEX IF NOT EXISTS idx_customers_status ON customers (status);

-- ----------------------------------------------------------------------------
-- Loyalty accounts: one account per customer, holding the points balance.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS loyalty_accounts (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    customer_id     uuid NOT NULL UNIQUE REFERENCES customers (id),
    points_balance  integer NOT NULL DEFAULT 0,
    tier            text,
    enrolled_at     timestamptz NOT NULL DEFAULT now(),
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE loyalty_accounts IS 'One loyalty account per customer, holding the points balance.';

CREATE INDEX IF NOT EXISTS idx_loyalty_accounts_tenant ON loyalty_accounts (tenant_id);

-- ----------------------------------------------------------------------------
-- Loyalty transactions: append-only points history. Points are earned,
-- redeemed or adjusted; history is never edited, only added to.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS loyalty_transactions (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id           uuid NOT NULL,
    loyalty_account_id  uuid NOT NULL REFERENCES loyalty_accounts (id),
    sale_id             uuid, -- references pos.sales, no FK across services
    points_delta        integer NOT NULL,
    txn_type            text NOT NULL CHECK (txn_type IN ('EARN', 'REDEEM', 'ADJUST')),
    created_at          timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE loyalty_transactions IS 'Append-only history of loyalty points earned, redeemed or adjusted.';

CREATE INDEX IF NOT EXISTS idx_loyalty_transactions_tenant ON loyalty_transactions (tenant_id);
CREATE INDEX IF NOT EXISTS idx_loyalty_transactions_account ON loyalty_transactions (loyalty_account_id);
CREATE INDEX IF NOT EXISTS idx_loyalty_transactions_sale ON loyalty_transactions (sale_id);

-- ----------------------------------------------------------------------------
-- Loyalty tiers: points thresholds and earn multipliers per tier.
-- -- TO CONFIRM: tier names, minimum points and multipliers at Phase 5.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS loyalty_tiers (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    name        text NOT NULL, -- TO CONFIRM: tier names at Phase 5
    min_points  integer NOT NULL, -- TO CONFIRM: minimum points per tier at Phase 5
    multiplier  numeric(3,2) NOT NULL, -- TO CONFIRM: earn multiplier per tier at Phase 5
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE loyalty_tiers IS 'Loyalty tiers with points thresholds and earn multipliers.';

CREATE INDEX IF NOT EXISTS idx_loyalty_tiers_tenant ON loyalty_tiers (tenant_id);
CREATE INDEX IF NOT EXISTS idx_loyalty_tiers_name ON loyalty_tiers (name);

-- ----------------------------------------------------------------------------
-- Customer addresses: one or more addresses per customer, one default.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS customer_addresses (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    customer_id     uuid NOT NULL REFERENCES customers (id),
    address_type    text NOT NULL CHECK (address_type IN ('HOME', 'WORK', 'OTHER')),
    address         jsonb NOT NULL,
    is_default      boolean NOT NULL DEFAULT false,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE customer_addresses IS 'Addresses for a customer, one marked as the default.';

CREATE INDEX IF NOT EXISTS idx_customer_addresses_tenant ON customer_addresses (tenant_id);
CREATE INDEX IF NOT EXISTS idx_customer_addresses_customer ON customer_addresses (customer_id);

-- ----------------------------------------------------------------------------
-- Outbox: events this service publishes to other services (transactional
-- outbox pattern). A relay reads PENDING rows and publishes them.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS outbox_events (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    aggregate_type  text NOT NULL,
    aggregate_id    uuid NOT NULL,
    event_type      text NOT NULL,
    payload         jsonb NOT NULL,
    occurred_at     timestamptz NOT NULL DEFAULT now(),
    published_at    timestamptz,
    status          text NOT NULL CHECK (status IN ('PENDING', 'PUBLISHED', 'FAILED'))
);
COMMENT ON TABLE outbox_events IS 'Events this service has to publish to other services.';

CREATE INDEX IF NOT EXISTS idx_outbox_events_tenant ON outbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_outbox_events_status ON outbox_events (status);
CREATE INDEX IF NOT EXISTS idx_outbox_events_aggregate ON outbox_events (aggregate_type, aggregate_id);

-- ----------------------------------------------------------------------------
-- Inbox: events received from other services, processed once (event_id is
-- the idempotency key for incoming events).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inbox_events (
    event_id    text PRIMARY KEY,
    tenant_id   uuid NOT NULL,
    received_at timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz,
    status      text NOT NULL
);
COMMENT ON TABLE inbox_events IS 'Events received from other services, each processed once.';

CREATE INDEX IF NOT EXISTS idx_inbox_events_tenant ON inbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_inbox_events_status ON inbox_events (status);

-- ============================================================================
-- Slice 10 Part A (2026-12-20) — Customer/loyalty backend core.
-- D-3 FROZEN by Babi: PHONE-FIRST identity, normalised mobile is the
-- customer identity key, unique per tenant among live customers.
-- Idempotent: safe to run once on an existing database (and re-run).
-- IMPORTANT on existing data: run the dedupe report first
-- (GET /api/customers/dedupe-report) and merge duplicates — the partial
-- unique index below will fail to build while duplicate live phones exist.
-- That failure is deliberate (fail-closed), not a script bug.
-- ============================================================================
SET search_path TO customer;

-- Customers: consent/preferences, merge pointer, erase tombstone, recency.
ALTER TABLE customers ADD COLUMN IF NOT EXISTS marketing_consent boolean NOT NULL DEFAULT false;
ALTER TABLE customers ADD COLUMN IF NOT EXISTS consent_updated_at timestamptz;
ALTER TABLE customers ADD COLUMN IF NOT EXISTS consent_source text;
ALTER TABLE customers ADD COLUMN IF NOT EXISTS preferred_channel text;
ALTER TABLE customers ADD COLUMN IF NOT EXISTS preferred_language text;
ALTER TABLE customers ADD COLUMN IF NOT EXISTS merged_into_customer_id uuid REFERENCES customers (id);
ALTER TABLE customers ADD COLUMN IF NOT EXISTS erased_at timestamptz;
ALTER TABLE customers ADD COLUMN IF NOT EXISTS last_purchase_at timestamptz;

-- Status lifecycle widens: ACTIVE / INACTIVE / MERGED / ERASED.
DO $$
BEGIN
    ALTER TABLE customers DROP CONSTRAINT IF EXISTS customers_status_check;
    ALTER TABLE customers DROP CONSTRAINT IF EXISTS "CK_Customers_Status";
    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                   WHERE conname = 'ck_customers_status_slice10') THEN
        ALTER TABLE customers ADD CONSTRAINT ck_customers_status_slice10
            CHECK (status IN ('ACTIVE', 'INACTIVE', 'MERGED', 'ERASED'));
    END IF;
END $$;

-- D-3: normalised phone unique per tenant among live customers.
-- MERGED/ERASED rows keep the number for history but leave the index,
-- so the survivor (or a re-registration after erase) can own it.
CREATE UNIQUE INDEX IF NOT EXISTS uq_customers_tenant_phone_live
    ON customers (tenant_id, phone)
    WHERE phone IS NOT NULL AND status IN ('ACTIVE', 'INACTIVE');
COMMENT ON COLUMN customers.phone IS
    'Normalised mobile (10-digit IN default) — the D-3 identity key, unique per tenant among live customers. Null only after privacy erase (tombstone) or on legacy rows awaiting dedupe.';

-- Loyalty accounts: points debt (clawback shortfall) + lifetime earned.
ALTER TABLE loyalty_accounts ADD COLUMN IF NOT EXISTS points_debt integer NOT NULL DEFAULT 0;
ALTER TABLE loyalty_accounts ADD COLUMN IF NOT EXISTS lifetime_earned integer NOT NULL DEFAULT 0;
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                   WHERE conname = 'ck_loyalty_accounts_non_negative') THEN
        ALTER TABLE loyalty_accounts ADD CONSTRAINT ck_loyalty_accounts_non_negative
            CHECK (points_balance >= 0 AND points_debt >= 0);
    END IF;
END $$;

-- Loyalty transactions: balance_after, idempotency, reason/reference,
-- earn base (proportional refund clawback), widened types.
ALTER TABLE loyalty_transactions ADD COLUMN IF NOT EXISTS balance_after integer;
ALTER TABLE loyalty_transactions ADD COLUMN IF NOT EXISTS idempotency_key text;
ALTER TABLE loyalty_transactions ADD COLUMN IF NOT EXISTS reason text;
ALTER TABLE loyalty_transactions ADD COLUMN IF NOT EXISTS reference_type text;
ALTER TABLE loyalty_transactions ADD COLUMN IF NOT EXISTS reference_id uuid;
ALTER TABLE loyalty_transactions ADD COLUMN IF NOT EXISTS earn_base_amount numeric(18,2);
DO $$
BEGIN
    ALTER TABLE loyalty_transactions DROP CONSTRAINT IF EXISTS loyalty_transactions_txn_type_check;
    ALTER TABLE loyalty_transactions DROP CONSTRAINT IF EXISTS "CK_LoyaltyTransactions_TxnType";
    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                   WHERE conname = 'ck_loyalty_transactions_txn_type_slice10') THEN
        ALTER TABLE loyalty_transactions ADD CONSTRAINT ck_loyalty_transactions_txn_type_slice10
            CHECK (txn_type IN ('EARN', 'REDEEM', 'ADJUST', 'EXPIRE', 'CLAWBACK',
                                'REDEEM_REVERSAL', 'MERGE_IN', 'MERGE_OUT'));
    END IF;
END $$;
CREATE UNIQUE INDEX IF NOT EXISTS uq_loyalty_transactions_idempotency
    ON loyalty_transactions (tenant_id, idempotency_key)
    WHERE idempotency_key IS NOT NULL;

-- Points lots: expiry-bearing remainder of each credit (FIFO consumption).
CREATE TABLE IF NOT EXISTS loyalty_points_lots (
    id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id             uuid NOT NULL,
    loyalty_account_id    uuid NOT NULL REFERENCES loyalty_accounts (id),
    source_transaction_id uuid REFERENCES loyalty_transactions (id),
    original_points       integer NOT NULL CHECK (original_points > 0),
    remaining_points      integer NOT NULL CHECK (remaining_points >= 0),
    expires_at            timestamptz NOT NULL,
    created_at            timestamptz NOT NULL DEFAULT now(),
    updated_at            timestamptz NOT NULL DEFAULT now(),
    created_by            uuid,
    updated_by            uuid,
    version               integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_loyalty_points_lots_account_expiry
    ON loyalty_points_lots (loyalty_account_id, expires_at);
CREATE INDEX IF NOT EXISTS idx_loyalty_points_lots_tenant
    ON loyalty_points_lots (tenant_id);

-- Opening lots for pre-Slice-10 balances (12-month expiry from migration),
-- so the expiry sweep and FIFO consumption see legacy points honestly.
INSERT INTO loyalty_points_lots (tenant_id, loyalty_account_id, original_points,
                                 remaining_points, expires_at)
SELECT a.tenant_id, a.id, a.points_balance, a.points_balance,
       now() + interval '12 months'
FROM loyalty_accounts a
WHERE a.points_balance > 0
  AND NOT EXISTS (SELECT 1 FROM loyalty_points_lots l
                  WHERE l.loyalty_account_id = a.id);

-- Segments: stored criteria definition (tier / points band / recency).
CREATE TABLE IF NOT EXISTS customer_segments (
    id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id                 uuid NOT NULL,
    name                      text NOT NULL,
    tier                      text,
    min_points                integer,
    max_points                integer,
    last_purchase_within_days integer,
    no_purchase_for_days      integer,
    require_marketing_consent boolean NOT NULL DEFAULT true,
    is_active                 boolean NOT NULL DEFAULT true,
    created_at                timestamptz NOT NULL DEFAULT now(),
    updated_at                timestamptz NOT NULL DEFAULT now(),
    created_by                uuid,
    updated_by                uuid,
    version                   integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_customer_segments_tenant ON customer_segments (tenant_id);

-- Campaigns: coupon offer targeted at a segment. Notification intent is a
-- placeholder only — nothing is sent until a vendor is frozen (Slice 14).
CREATE TABLE IF NOT EXISTS campaigns (
    id                   uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id            uuid NOT NULL,
    name                 text NOT NULL,
    segment_id           uuid NOT NULL REFERENCES customer_segments (id),
    status               text NOT NULL DEFAULT 'DRAFT'
                         CHECK (status IN ('DRAFT', 'ACTIVE', 'ENDED')),
    coupon_value_type    text NOT NULL CHECK (coupon_value_type IN ('FLAT', 'PERCENT')),
    coupon_value         numeric(18,2) NOT NULL CHECK (coupon_value > 0),
    min_bill_amount      numeric(18,2) NOT NULL DEFAULT 0,
    max_discount         numeric(18,2),
    coupon_validity_days integer NOT NULL DEFAULT 30 CHECK (coupon_validity_days > 0),
    code_prefix          text NOT NULL DEFAULT 'CPN',
    notification_intent  text NOT NULL DEFAULT 'NOT_SENT_PLACEHOLDER',
    created_at           timestamptz NOT NULL DEFAULT now(),
    updated_at           timestamptz NOT NULL DEFAULT now(),
    created_by           uuid,
    updated_by           uuid,
    version              integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_campaigns_tenant ON campaigns (tenant_id);

-- Coupons: one single-use code per campaign member; redemption linkage.
CREATE TABLE IF NOT EXISTS coupons (
    id               uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id        uuid NOT NULL,
    campaign_id      uuid NOT NULL REFERENCES campaigns (id),
    customer_id      uuid NOT NULL REFERENCES customers (id),
    code             text NOT NULL,
    value_type       text NOT NULL CHECK (value_type IN ('FLAT', 'PERCENT')),
    value            numeric(18,2) NOT NULL,
    min_bill_amount  numeric(18,2) NOT NULL DEFAULT 0,
    max_discount     numeric(18,2),
    status           text NOT NULL DEFAULT 'ISSUED'
                     CHECK (status IN ('ISSUED', 'REDEEMED', 'EXPIRED', 'VOID')),
    valid_from       timestamptz NOT NULL,
    valid_until      timestamptz NOT NULL,
    redeemed_at      timestamptz,
    redeemed_sale_id uuid, -- references pos.sales, no FK across services
    discount_amount  numeric(18,2),
    created_at       timestamptz NOT NULL DEFAULT now(),
    updated_at       timestamptz NOT NULL DEFAULT now(),
    created_by       uuid,
    updated_by       uuid,
    version          integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code),
    UNIQUE (campaign_id, customer_id)
);
CREATE INDEX IF NOT EXISTS idx_coupons_customer ON coupons (customer_id);
CREATE INDEX IF NOT EXISTS idx_coupons_redeemed_sale ON coupons (redeemed_sale_id);
CREATE INDEX IF NOT EXISTS idx_coupons_tenant ON coupons (tenant_id);

-- Udhaar: customer credit account (limit/balance in Customer; Finance
-- receivable posting is Slice 12).
CREATE TABLE IF NOT EXISTS customer_credit_accounts (
    id             uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id      uuid NOT NULL,
    customer_id    uuid NOT NULL UNIQUE REFERENCES customers (id),
    credit_limit   numeric(18,2) NOT NULL DEFAULT 0 CHECK (credit_limit >= 0),
    balance_due    numeric(18,2) NOT NULL DEFAULT 0 CHECK (balance_due >= 0),
    status         text NOT NULL DEFAULT 'ACTIVE'
                   CHECK (status IN ('ACTIVE', 'BLOCKED')),
    last_debit_at  timestamptz,
    last_payment_at timestamptz,
    created_at     timestamptz NOT NULL DEFAULT now(),
    updated_at     timestamptz NOT NULL DEFAULT now(),
    created_by     uuid,
    updated_by     uuid,
    version        integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_customer_credit_accounts_tenant
    ON customer_credit_accounts (tenant_id);

-- Udhaar ledger: append-only amounts; remaining_amount is the FIFO
-- allocation projection that drives ageing.
CREATE TABLE IF NOT EXISTS customer_credit_transactions (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id         uuid NOT NULL,
    credit_account_id uuid NOT NULL REFERENCES customer_credit_accounts (id),
    customer_id       uuid NOT NULL,
    sale_id           uuid, -- references pos.sales, no FK across services
    txn_type          text NOT NULL CHECK (txn_type IN ('DEBIT', 'REPAYMENT', 'REVERSAL')),
    amount            numeric(18,2) NOT NULL CHECK (amount > 0),
    remaining_amount  numeric(18,2) NOT NULL DEFAULT 0,
    balance_after     numeric(18,2) NOT NULL,
    due_date          date,
    idempotency_key   text,
    reason            text,
    created_at        timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_customer_credit_transactions_idempotency
    ON customer_credit_transactions (tenant_id, idempotency_key)
    WHERE idempotency_key IS NOT NULL;
CREATE INDEX IF NOT EXISTS idx_customer_credit_transactions_account
    ON customer_credit_transactions (credit_account_id);
CREATE INDEX IF NOT EXISTS idx_customer_credit_transactions_customer
    ON customer_credit_transactions (customer_id);
CREATE INDEX IF NOT EXISTS idx_customer_credit_transactions_sale
    ON customer_credit_transactions (sale_id);
CREATE INDEX IF NOT EXISTS idx_customer_credit_transactions_tenant
    ON customer_credit_transactions (tenant_id);

-- Audit: merge / erase / consent / credit-limit / clawback-shortfall / export.
CREATE TABLE IF NOT EXISTS customer_audit_log (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    customer_id uuid NOT NULL,
    action      text NOT NULL,
    actor_id    uuid,
    approver_id uuid,
    reason      text,
    detail      text,
    created_at  timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS idx_customer_audit_log_customer
    ON customer_audit_log (customer_id);
CREATE INDEX IF NOT EXISTS idx_customer_audit_log_tenant
    ON customer_audit_log (tenant_id);

-- ============================================================================
-- C6 storefront auth (gaps G3/G4, Babi approved additive backend 2026-12-21).
-- Idempotent: safe to re-run this whole file / this block on an existing
-- database. OTP codes and refresh tokens are stored ONLY as hashes.
-- ============================================================================
SET search_path TO customer;

CREATE TABLE IF NOT EXISTS storefront_otp_challenges (
    id           uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id    uuid NOT NULL,
    phone        text NOT NULL, -- normalised mobile (D-3 identity key)
    code_hash    text NOT NULL, -- salted SHA-256 hex; code itself never stored
    salt         text NOT NULL,
    attempts     integer NOT NULL DEFAULT 0 CHECK (attempts >= 0),
    expires_at   timestamptz NOT NULL,
    consumed_at  timestamptz,
    created_at   timestamptz NOT NULL DEFAULT now(),
    updated_at   timestamptz NOT NULL DEFAULT now(),
    created_by   uuid,
    updated_by   uuid,
    version      integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_storefront_otp_tenant_phone_created
    ON storefront_otp_challenges (tenant_id, phone, created_at);

CREATE TABLE IF NOT EXISTS storefront_refresh_sessions (
    id                     uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id              uuid NOT NULL,
    customer_id            uuid NOT NULL REFERENCES customers (id),
    family_id              uuid NOT NULL,
    token_hash             text NOT NULL, -- SHA-256 hex; token itself never stored
    expires_at             timestamptz NOT NULL,
    revoked_at             timestamptz,
    replaced_by_session_id uuid,
    created_at             timestamptz NOT NULL DEFAULT now(),
    updated_at             timestamptz NOT NULL DEFAULT now(),
    created_by             uuid,
    updated_by             uuid,
    version                integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_storefront_refresh_token_hash
    ON storefront_refresh_sessions (token_hash);
CREATE INDEX IF NOT EXISTS idx_storefront_refresh_tenant_customer
    ON storefront_refresh_sessions (tenant_id, customer_id);
CREATE INDEX IF NOT EXISTS idx_storefront_refresh_family
    ON storefront_refresh_sessions (family_id);
