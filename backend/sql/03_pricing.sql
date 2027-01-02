-- ============================================================
-- Anaya Platform — Pricing Service
-- Module: Pricing & Promotions (D2 Module 14)
-- Database: anaya_pricing
-- Source docs: D5 Data Model; R1-R4 ecosystem revisions;
--   M01 freeze draft (Option B, 2026-11-16); planning-steps PDF
--   (distributed microservices direction, 2026-11-17)
-- Ginesys: Unknown — to verify
-- PostgreSQL 16. DDL only — no seed data.
-- ============================================================

CREATE SCHEMA IF NOT EXISTS pricing;
SET search_path TO pricing;

-- ------------------------------------------------------------
-- price_lists
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS price_lists (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    code            text NOT NULL,
    name            text NOT NULL,
    scope           text NOT NULL CHECK (scope IN ('CENTRAL', 'STORE')),
    store_id        uuid,
    currency        text NOT NULL DEFAULT 'INR',
    status          text NOT NULL CHECK (status IN ('DRAFT', 'ACTIVE', 'ARCHIVED')),
    effective_from  date,
    effective_to    date,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
-- store_id references identity.stores, no FK across services
COMMENT ON TABLE price_lists IS 'A set of prices, either central for all stores or for one store.';
CREATE INDEX IF NOT EXISTS idx_price_lists_tenant_id ON price_lists (tenant_id);
CREATE INDEX IF NOT EXISTS idx_price_lists_store_id ON price_lists (store_id);

-- ------------------------------------------------------------
-- price_list_items
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS price_list_items (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    price_list_id   uuid NOT NULL REFERENCES price_lists (id),
    sku_id          uuid NOT NULL,
    mrp             numeric(18,2),
    selling_price   numeric(18,2),
    valid_from      date NOT NULL,
    valid_to        date,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1,
    UNIQUE (price_list_id, sku_id, valid_from)
);
-- sku_id references catalog.skus, no FK across services
COMMENT ON TABLE price_list_items IS 'One product price inside one price list, with the dates it is valid for.';
CREATE INDEX IF NOT EXISTS idx_price_list_items_tenant_id ON price_list_items (tenant_id);
CREATE INDEX IF NOT EXISTS idx_price_list_items_price_list_id ON price_list_items (price_list_id);
CREATE INDEX IF NOT EXISTS idx_price_list_items_sku_id ON price_list_items (sku_id);

-- ------------------------------------------------------------
-- discount_rules
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS discount_rules (
    id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id             uuid NOT NULL,
    code                  text NOT NULL,
    name                  text NOT NULL,
    discount_type         text NOT NULL CHECK (discount_type IN ('PERCENT', 'FLAT')),
    value                 numeric(18,2) NOT NULL,
    max_discount_amount   numeric(18,2),
    valid_from            date,
    valid_to              date,
    status                text NOT NULL CHECK (status IN ('DRAFT', 'ACTIVE', 'ARCHIVED')),
    created_at            timestamptz NOT NULL DEFAULT now(),
    updated_at            timestamptz NOT NULL DEFAULT now(),
    created_by            uuid,
    updated_by            uuid,
    version               integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE discount_rules IS 'A standing discount rule, either a percentage or a flat amount, with a cap.';
CREATE INDEX IF NOT EXISTS idx_discount_rules_tenant_id ON discount_rules (tenant_id);

-- ------------------------------------------------------------
-- promotions
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS promotions (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    code            text NOT NULL,
    name            text NOT NULL,
    promotion_type  text,
    starts_at       timestamptz,
    ends_at         timestamptz,
    status          text NOT NULL CHECK (status IN ('DRAFT', 'ACTIVE', 'ENDED', 'CANCELLED')),
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE promotions IS 'A time-limited offer running across chosen products.';
CREATE INDEX IF NOT EXISTS idx_promotions_tenant_id ON promotions (tenant_id);

-- ------------------------------------------------------------
-- promotion_skus (junction)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS promotion_skus (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    promotion_id    uuid NOT NULL REFERENCES promotions (id),
    sku_id          uuid NOT NULL,
    discount_type   text NOT NULL CHECK (discount_type IN ('PERCENT', 'FLAT')),
    value           numeric(18,2) NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now()
);
-- sku_id references catalog.skus, no FK across services
COMMENT ON TABLE promotion_skus IS 'Which products a promotion applies to, and the discount on each.';
CREATE INDEX IF NOT EXISTS idx_promotion_skus_tenant_id ON promotion_skus (tenant_id);
CREATE INDEX IF NOT EXISTS idx_promotion_skus_promotion_id ON promotion_skus (promotion_id);
CREATE INDEX IF NOT EXISTS idx_promotion_skus_sku_id ON promotion_skus (sku_id);

-- ------------------------------------------------------------
-- price_change_requests
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS price_change_requests (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id           uuid NOT NULL,
    sku_id              uuid NOT NULL,
    old_price           numeric(18,2),
    new_price           numeric(18,2) NOT NULL,
    reason              text,
    requested_by        uuid,
    status              text NOT NULL CHECK (status IN ('DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'REJECTED', 'APPLIED')),
    approved_by         uuid,
    margin_check_passed boolean,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    created_by          uuid,
    updated_by          uuid,
    version             integer NOT NULL DEFAULT 1
);
-- sku_id references catalog.skus, no FK across services
-- A06 margin-breaking price change needs dual approval + margin check
COMMENT ON TABLE price_change_requests IS 'A proposed price change that must be approved before it takes effect.';
CREATE INDEX IF NOT EXISTS idx_price_change_requests_tenant_id ON price_change_requests (tenant_id);
CREATE INDEX IF NOT EXISTS idx_price_change_requests_sku_id ON price_change_requests (sku_id);
CREATE INDEX IF NOT EXISTS idx_price_change_requests_status ON price_change_requests (status);

-- ------------------------------------------------------------
-- price_history (append-only)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS price_history (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    sku_id          uuid NOT NULL,
    price_list_id   uuid REFERENCES price_lists (id),
    old_price       numeric(18,2),
    new_price       numeric(18,2),
    changed_by      uuid,
    reason          text,
    created_at      timestamptz NOT NULL DEFAULT now()
);
-- sku_id references catalog.skus, no FK across services
COMMENT ON TABLE price_history IS 'A permanent record of every price change; rows are never edited or deleted.';
CREATE INDEX IF NOT EXISTS idx_price_history_tenant_id ON price_history (tenant_id);
CREATE INDEX IF NOT EXISTS idx_price_history_sku_id ON price_history (sku_id);
CREATE INDEX IF NOT EXISTS idx_price_history_price_list_id ON price_history (price_list_id);

-- ------------------------------------------------------------
-- outbox_events (transactional outbox)
-- ------------------------------------------------------------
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
COMMENT ON TABLE outbox_events IS 'Events waiting to be published to other services; written in the same transaction as the change.';
CREATE INDEX IF NOT EXISTS idx_outbox_events_tenant_id ON outbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_outbox_events_status ON outbox_events (status);
CREATE INDEX IF NOT EXISTS idx_outbox_events_aggregate ON outbox_events (aggregate_type, aggregate_id);

-- ------------------------------------------------------------
-- inbox_events (idempotent consumer log)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inbox_events (
    event_id     text PRIMARY KEY,
    tenant_id    uuid NOT NULL,
    received_at  timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz,
    status       text NOT NULL CHECK (status IN ('RECEIVED', 'PROCESSED', 'FAILED'))
);
COMMENT ON TABLE inbox_events IS 'Events received from other services, kept so each one is processed only once.';
CREATE INDEX IF NOT EXISTS idx_inbox_events_tenant_id ON inbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_inbox_events_status ON inbox_events (status);

-- ============================================================
-- Slice 11 (2026-12-20) pricing rules engine (S-E9.7) + promotion rule
-- fields for the POS pack. Idempotent; run once on existing DBs.
-- ============================================================
SET search_path TO pricing;
ALTER TABLE promotions ADD COLUMN IF NOT EXISTS percent_off numeric(5,2);
ALTER TABLE promotions ADD COLUMN IF NOT EXISTS threshold_amount numeric(18,2);
ALTER TABLE promotions ADD COLUMN IF NOT EXISTS amount_off numeric(18,2);
ALTER TABLE promotions ADD COLUMN IF NOT EXISTS buy_qty numeric(18,4);
ALTER TABLE promotions ADD COLUMN IF NOT EXISTS get_qty numeric(18,4);
ALTER TABLE promotions ADD COLUMN IF NOT EXISTS rule_sku_id uuid;
ALTER TABLE promotions ADD COLUMN IF NOT EXISTS stackable boolean NOT NULL DEFAULT false;
CREATE TABLE IF NOT EXISTS pricing_rules (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    code text NOT NULL, name text NOT NULL, rule_type text NOT NULL,
    priority integer NOT NULL DEFAULT 100, stackable boolean NOT NULL DEFAULT false,
    exclusivity_group text, sku_id uuid, category_id uuid, min_qty numeric(18,4),
    threshold_amount numeric(18,2), value numeric(18,2) NOT NULL, max_discount_amount numeric(18,2),
    buy_qty numeric(18,4), get_qty numeric(18,4), bundle_sku_ids_json jsonb, coupon_code text,
    valid_from timestamptz, valid_to timestamptz, status text NOT NULL DEFAULT 'DRAFT',
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_pricing_rules ON pricing_rules (tenant_id, code);
