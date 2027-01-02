-- ============================================================================
-- Anaya Platform — Returns microservice
-- Service : returns
-- Module  : Returns & Refunds (D2 module 10) — return states R-0–R-11
-- Database: anaya_returns  (database name noted here only; create it separately)
-- Source  : D5 Data Model, R3 Allocate/Sell/Fulfil (returns R-0–R-11,
--           quarantine until inspected), R4 Settle/Analyze/Learn (anomaly A03
--           refund fraud), M01 freeze (Option B),
--           Phase 1 PlantUML (Detail 2 — Allocate-to-Fulfil)
-- Ginesys: Unknown — to verify
-- Notes   : PostgreSQL 16. DDL only, no seed data. Cross-service references are
--           plain uuid columns with no FK across services (see comments).
--           Returned goods sit in quarantine until inspected — a return is
--           never restocked on receipt alone.
-- ============================================================================

CREATE SCHEMA IF NOT EXISTS returns;
SET search_path TO returns;

-- ----------------------------------------------------------------------------
-- Returns: one return document, from receipt through inspection to
-- restock, exchange, refund or disposal (states R-0–R-11).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS returns (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    return_number   text NOT NULL UNIQUE,
    source_type     text NOT NULL CHECK (source_type IN ('POS_SALE', 'ORDER')),
    source_id       uuid NOT NULL, -- references pos.sales or orders.orders, no FK across services
    store_id        uuid, -- references master.organisation store, no FK across services.
                    -- Required at receipt since 2026-12-19 (enforced in the
                    -- Returns service, integration pass §7.2(a)); the column
                    -- stays nullable for rows created before the rule.
    customer_id     uuid, -- references customer.customers, no FK across services
    status          text NOT NULL CHECK (status IN ('RECEIVED', 'UNDER_INSPECTION', 'RESTOCKED', 'EXCHANGED', 'REFUNDED', 'DISPOSED', 'CLOSED')),
    reason_code     text NOT NULL, -- TO CONFIRM: return reason-code set (M01 ORG-12–14)
    return_date     date NOT NULL,
    idempotency_key text NOT NULL UNIQUE,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE returns IS 'One return, from receipt through inspection to restock, refund or disposal.';

CREATE INDEX IF NOT EXISTS idx_returns_tenant ON returns (tenant_id);
CREATE INDEX IF NOT EXISTS idx_returns_source ON returns (source_type, source_id);
CREATE INDEX IF NOT EXISTS idx_returns_customer ON returns (customer_id);
CREATE INDEX IF NOT EXISTS idx_returns_status ON returns (status);

-- ----------------------------------------------------------------------------
-- Return lines: one SKU per line, with how much was restocked or disposed
-- after inspection. Nothing is restocked before inspection. returned_value
-- is the price snapshot of the returned goods on the line (line total, from
-- the source sale/order at receipt, stored once — D-A9, 2026-12-19); the
-- refund cap is the sum over the return's lines.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS return_lines (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    return_id       uuid NOT NULL REFERENCES returns (id),
    sku_id          uuid NOT NULL, -- references catalog.skus, no FK across services
    qty_returned    numeric(18,4) NOT NULL,
    qty_restocked   numeric(18,4) NOT NULL DEFAULT 0,
    qty_disposed    numeric(18,4) NOT NULL DEFAULT 0,
    returned_value  numeric(18,2) NOT NULL DEFAULT 0 CHECK (returned_value >= 0),
    condition       text NOT NULL CHECK (condition IN ('GOOD', 'DAMAGED', 'EXPIRED')),
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE return_lines IS 'Items on one return, with inspected condition and restocked or disposed quantities.';

CREATE INDEX IF NOT EXISTS idx_return_lines_tenant ON return_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_return_lines_return ON return_lines (return_id);
CREATE INDEX IF NOT EXISTS idx_return_lines_sku ON return_lines (sku_id);

-- ----------------------------------------------------------------------------
-- Inspections: the decision on returned goods — restock, refurbish or
-- dispose. No restock happens without an inspection row.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inspections (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    return_id   uuid NOT NULL REFERENCES returns (id),
    inspector   uuid NOT NULL,
    result      text NOT NULL CHECK (result IN ('RESTOCK', 'REFURBISH', 'DISPOSE')),
    remarks     text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE inspections IS 'Inspection decision on returned goods: restock, refurbish or dispose.';

CREATE INDEX IF NOT EXISTS idx_inspections_tenant ON inspections (tenant_id);
CREATE INDEX IF NOT EXISTS idx_inspections_return ON inspections (return_id);

-- ----------------------------------------------------------------------------
-- Refunds: money back to the customer. Approval is separate from processing,
-- so a refund can be held for review (anomaly A03 refund fraud).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS refunds (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    return_id       uuid NOT NULL REFERENCES returns (id),
    amount          numeric(18,2) NOT NULL,
    method          text NOT NULL CHECK (method IN ('CASH', 'UPI', 'CARD', 'BANK')),
    status          text NOT NULL CHECK (status IN ('PENDING', 'APPROVED', 'PROCESSED', 'FAILED')),
    processed_at    timestamptz,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE refunds IS 'Money refunded for a return, approved separately from processing.';

CREATE INDEX IF NOT EXISTS idx_refunds_tenant ON refunds (tenant_id);
CREATE INDEX IF NOT EXISTS idx_refunds_return ON refunds (return_id);
CREATE INDEX IF NOT EXISTS idx_refunds_status ON refunds (status);

-- ----------------------------------------------------------------------------
-- Exchanges: replacement item given for a returned item, with any price
-- difference owed by either side.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS exchanges (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    return_id       uuid NOT NULL REFERENCES returns (id),
    new_sku_id      uuid NOT NULL, -- references catalog.skus, no FK across services
    qty             numeric(18,4) NOT NULL,
    price_difference numeric(18,2) NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE exchanges IS 'Replacement item given for a return, with the price difference.';

CREATE INDEX IF NOT EXISTS idx_exchanges_tenant ON exchanges (tenant_id);
CREATE INDEX IF NOT EXISTS idx_exchanges_return ON exchanges (return_id);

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

-- Slice 10 Part B: customer phone captured at return receipt;
-- UDHAAR/POINTS refund methods (refund lands in Customer). Existing
-- DBs: run once.
ALTER TABLE returns ADD COLUMN IF NOT EXISTS customer_phone text;
COMMENT ON COLUMN returns.customer_phone IS 'Normalised phone captured at receipt (D-3 phone-first identity).';
ALTER TABLE refunds DROP CONSTRAINT IF EXISTS refunds_method_check;
ALTER TABLE refunds DROP CONSTRAINT IF EXISTS "CK_Refunds_Method";
ALTER TABLE refunds ADD CONSTRAINT refunds_method_check
    CHECK (method IN ('CASH','UPI','CARD','BANK','UDHAAR','POINTS'));

-- Slice 12 (S-E10.11/S-E10.12): tax snapshot on return lines so refund tax
-- reversal is computed from the stored snapshot, never caller-declared.
-- Idempotent block: run once on existing DBs.
SET search_path TO returns;
ALTER TABLE return_lines ADD COLUMN IF NOT EXISTS tax_amount numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE return_lines ADD COLUMN IF NOT EXISTS cgst_amount numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE return_lines ADD COLUMN IF NOT EXISTS sgst_amount numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE return_lines ADD COLUMN IF NOT EXISTS igst_amount numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE return_lines ADD COLUMN IF NOT EXISTS cess_amount numeric(18,2) NOT NULL DEFAULT 0;

-- Slice A (2026-12-26) append: return cancel before outcome.
ALTER TABLE returns.returns DROP CONSTRAINT IF EXISTS returns_status_check;
ALTER TABLE returns.returns DROP CONSTRAINT IF EXISTS "CK_Returns_Status";
ALTER TABLE returns.returns ADD CONSTRAINT "CK_Returns_Status"
  CHECK (status IN ('RECEIVED','UNDER_INSPECTION','RESTOCKED','EXCHANGED','REFUNDED','DISPOSED','CLOSED','CANCELLED'));
