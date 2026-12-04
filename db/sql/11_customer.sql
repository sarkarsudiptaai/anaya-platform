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
--           D-3 customer identity key is deferred to Phase 5: identity_key_type
--           defaults to PHONE for now and the customer master is structure
--           only until Phase 5.
-- ============================================================================

CREATE SCHEMA IF NOT EXISTS customer;
SET search_path TO customer;

-- ----------------------------------------------------------------------------
-- Customers: one row per customer. Prototype demo names are NOT seeded here.
-- -- TO CONFIRM: customer names (M01: customer master freezes in Phase 5).
-- ----------------------------------------------------------------------------
CREATE TABLE customers (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    code            text NOT NULL,
    full_name       text NOT NULL, -- TO CONFIRM: customer names at Phase 5 freeze
    phone           text,
    email           text,
    identity_key_type text NOT NULL DEFAULT 'PHONE', -- D-3 deferred to Phase 5
    status          text NOT NULL CHECK (status IN ('ACTIVE', 'INACTIVE')),
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE customers IS 'One customer, identified by phone until the Phase 5 identity decision.';

CREATE INDEX idx_customers_tenant ON customers (tenant_id);
CREATE INDEX idx_customers_phone ON customers (phone);
CREATE INDEX idx_customers_email ON customers (email);
CREATE INDEX idx_customers_status ON customers (status);

-- ----------------------------------------------------------------------------
-- Loyalty accounts: one account per customer, holding the points balance.
-- ----------------------------------------------------------------------------
CREATE TABLE loyalty_accounts (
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

CREATE INDEX idx_loyalty_accounts_tenant ON loyalty_accounts (tenant_id);

-- ----------------------------------------------------------------------------
-- Loyalty transactions: append-only points history. Points are earned,
-- redeemed or adjusted; history is never edited, only added to.
-- ----------------------------------------------------------------------------
CREATE TABLE loyalty_transactions (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id           uuid NOT NULL,
    loyalty_account_id  uuid NOT NULL REFERENCES loyalty_accounts (id),
    sale_id             uuid, -- references pos.sales, no FK across services
    points_delta        integer NOT NULL,
    txn_type            text NOT NULL CHECK (txn_type IN ('EARN', 'REDEEM', 'ADJUST')),
    created_at          timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE loyalty_transactions IS 'Append-only history of loyalty points earned, redeemed or adjusted.';

CREATE INDEX idx_loyalty_transactions_tenant ON loyalty_transactions (tenant_id);
CREATE INDEX idx_loyalty_transactions_account ON loyalty_transactions (loyalty_account_id);
CREATE INDEX idx_loyalty_transactions_sale ON loyalty_transactions (sale_id);

-- ----------------------------------------------------------------------------
-- Loyalty tiers: points thresholds and earn multipliers per tier.
-- -- TO CONFIRM: tier names, minimum points and multipliers at Phase 5.
-- ----------------------------------------------------------------------------
CREATE TABLE loyalty_tiers (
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

CREATE INDEX idx_loyalty_tiers_tenant ON loyalty_tiers (tenant_id);
CREATE INDEX idx_loyalty_tiers_name ON loyalty_tiers (name);

-- ----------------------------------------------------------------------------
-- Customer addresses: one or more addresses per customer, one default.
-- ----------------------------------------------------------------------------
CREATE TABLE customer_addresses (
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

CREATE INDEX idx_customer_addresses_tenant ON customer_addresses (tenant_id);
CREATE INDEX idx_customer_addresses_customer ON customer_addresses (customer_id);

-- ----------------------------------------------------------------------------
-- Outbox: events this service publishes to other services (transactional
-- outbox pattern). A relay reads PENDING rows and publishes them.
-- ----------------------------------------------------------------------------
CREATE TABLE outbox_events (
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

CREATE INDEX idx_outbox_events_tenant ON outbox_events (tenant_id);
CREATE INDEX idx_outbox_events_status ON outbox_events (status);
CREATE INDEX idx_outbox_events_aggregate ON outbox_events (aggregate_type, aggregate_id);

-- ----------------------------------------------------------------------------
-- Inbox: events received from other services, processed once (event_id is
-- the idempotency key for incoming events).
-- ----------------------------------------------------------------------------
CREATE TABLE inbox_events (
    event_id    text PRIMARY KEY,
    tenant_id   uuid NOT NULL,
    received_at timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz,
    status      text NOT NULL
);
COMMENT ON TABLE inbox_events IS 'Events received from other services, each processed once.';

CREATE INDEX idx_inbox_events_tenant ON inbox_events (tenant_id);
CREATE INDEX idx_inbox_events_status ON inbox_events (status);
