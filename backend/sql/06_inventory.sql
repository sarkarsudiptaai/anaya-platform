-- ============================================================
-- Anaya Platform — Backend Framework
-- Service: Inventory (06)
-- Module: Inventory / Stock Ledger & Availability
-- Database: anaya_inventory (PostgreSQL 16)
-- Sources: D2/D3 module & process matrices, D5 data model,
--          R1 re-baseline, R3 allocate/sell/fulfil (ATP rules
--          ATP-01–ATP-16, offline sync OFF-01–OFF-10),
--          M01 freeze draft (retail masters)
-- Ginesys: Unknown — to verify
-- Notes:
--   * One database per service. No foreign keys across services;
--     cross-service references are plain uuid columns (see comments).
--   * Quantities = numeric(18,4). This service holds quantities
--     ONLY — never money columns (see inventory_ledger).
--   * Every table is tenant-scoped (tenant_id).
--   * DDL only — no seed data in this file.
-- ============================================================

CREATE SCHEMA IF NOT EXISTS inventory;
SET search_path TO inventory;

-- ------------------------------------------------------------
-- batches
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS batches (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    batch_code text NOT NULL,
    manufacturing_date date,
    expiry_date date,
    status text NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'EXPIRED', 'RECALLED', 'DISPOSED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, sku_id, batch_code)
);
COMMENT ON TABLE batches IS 'Product batches for traceability, with manufacturing and expiry dates where the product needs them.';
CREATE INDEX IF NOT EXISTS idx_batches_tenant_id ON batches (tenant_id);
CREATE INDEX IF NOT EXISTS idx_batches_sku_id ON batches (sku_id);
CREATE INDEX IF NOT EXISTS idx_batches_status ON batches (tenant_id, status);

-- ------------------------------------------------------------
-- inventory_ledger (append-only)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inventory_ledger (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    store_id uuid NOT NULL, -- references identity.stores, no FK across services
    document_type text NOT NULL,
    document_id uuid NOT NULL,
    document_number text,
    movement_type text NOT NULL CHECK (movement_type IN ('IN', 'OUT', 'TRANSFER_IN', 'TRANSFER_OUT', 'ADJUSTMENT')),
    qty numeric(18,4) NOT NULL,
    uom_id uuid, -- references catalog.uoms, no FK across services
    batch_id uuid, -- references inventory.batches, no FK across services
    idempotency_key text UNIQUE,
    created_at timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE inventory_ledger IS 'Append-only ledger of every stock movement. Quantities only, never money columns. Rows are never updated or deleted; a correction is a new reversing movement.';
CREATE INDEX IF NOT EXISTS idx_inventory_ledger_tenant_id ON inventory_ledger (tenant_id);
CREATE INDEX IF NOT EXISTS idx_inventory_ledger_sku_store ON inventory_ledger (sku_id, store_id);
CREATE INDEX IF NOT EXISTS idx_inventory_ledger_document ON inventory_ledger (document_type, document_id);
CREATE INDEX IF NOT EXISTS idx_inventory_ledger_batch_id ON inventory_ledger (batch_id);

-- ------------------------------------------------------------
-- stock_balances
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS stock_balances (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    store_id uuid NOT NULL, -- references identity.stores, no FK across services
    physical_qty numeric(18,4) NOT NULL DEFAULT 0,
    reserved_qty numeric(18,4) NOT NULL DEFAULT 0,
    allocated_qty numeric(18,4) NOT NULL DEFAULT 0,
    quarantined_qty numeric(18,4) NOT NULL DEFAULT 0,
    available_qty numeric(18,4) GENERATED ALWAYS AS (physical_qty - reserved_qty - allocated_qty - quarantined_qty) STORED,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, sku_id, store_id)
);
COMMENT ON TABLE stock_balances IS 'Current stock per product per store, projected from the ledger. Available stock is physical stock less reserved, allocated and quarantined stock.';
CREATE INDEX IF NOT EXISTS idx_stock_balances_tenant_id ON stock_balances (tenant_id);
CREATE INDEX IF NOT EXISTS idx_stock_balances_sku_id ON stock_balances (sku_id);

-- ------------------------------------------------------------
-- stock_reservations
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS stock_reservations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    store_id uuid NOT NULL, -- references identity.stores, no FK across services
    source_type text NOT NULL CHECK (source_type IN ('POS', 'B2B', 'OMS')),
    source_id uuid NOT NULL,
    qty numeric(18,4) NOT NULL,
    qty_consumed numeric(18,4) NOT NULL DEFAULT 0 CHECK (qty_consumed >= 0 AND qty_consumed <= qty), -- partial dispatch consume (L5); remaining = qty - qty_consumed
    status text NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'RELEASED', 'CONSUMED', 'EXPIRED')),
    expires_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE stock_reservations IS 'Stock held for a sale or order until it is completed or the hold runs out. First confirmed reservation wins.';
CREATE INDEX IF NOT EXISTS idx_stock_reservations_tenant_id ON stock_reservations (tenant_id);
CREATE INDEX IF NOT EXISTS idx_stock_reservations_sku_store ON stock_reservations (sku_id, store_id);
CREATE INDEX IF NOT EXISTS idx_stock_reservations_source ON stock_reservations (source_type, source_id);
CREATE INDEX IF NOT EXISTS idx_stock_reservations_status ON stock_reservations (tenant_id, status);

-- ------------------------------------------------------------
-- stock_allocations
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS stock_allocations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    from_store_id uuid NOT NULL, -- references identity.stores, no FK across services
    to_store_id uuid, -- references identity.stores, no FK across services
    channel text,
    qty numeric(18,4) NOT NULL,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'APPROVED', 'COMPLETED', 'CANCELLED')),
    atp_rule_ref text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE stock_allocations IS 'Stock allocated from one store or warehouse to another store or sales channel, checked against available stock.';
CREATE INDEX IF NOT EXISTS idx_stock_allocations_tenant_id ON stock_allocations (tenant_id);
CREATE INDEX IF NOT EXISTS idx_stock_allocations_sku_id ON stock_allocations (sku_id);
CREATE INDEX IF NOT EXISTS idx_stock_allocations_status ON stock_allocations (tenant_id, status);

-- ------------------------------------------------------------
-- stock_adjustments
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS stock_adjustments (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    store_id uuid NOT NULL, -- references identity.stores, no FK across services
    qty_delta numeric(18,4) NOT NULL,
    reason_code text NOT NULL,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'POSTED', 'REJECTED')),
    approved_by uuid,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE stock_adjustments IS 'Manual stock corrections. Adjustments need approval and post to the ledger, they never edit past ledger rows.';
CREATE INDEX IF NOT EXISTS idx_stock_adjustments_tenant_id ON stock_adjustments (tenant_id);
CREATE INDEX IF NOT EXISTS idx_stock_adjustments_sku_store ON stock_adjustments (sku_id, store_id);
CREATE INDEX IF NOT EXISTS idx_stock_adjustments_status ON stock_adjustments (tenant_id, status);

-- ------------------------------------------------------------
-- cycle_counts
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS cycle_counts (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    store_id uuid NOT NULL, -- references identity.stores, no FK across services
    count_date date NOT NULL,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'IN_PROGRESS', 'COMPLETED', 'POSTED')),
    counted_by uuid,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE cycle_counts IS 'Planned physical stock counts for a store on a date.';
CREATE INDEX IF NOT EXISTS idx_cycle_counts_tenant_id ON cycle_counts (tenant_id);
CREATE INDEX IF NOT EXISTS idx_cycle_counts_store_id ON cycle_counts (store_id);
CREATE INDEX IF NOT EXISTS idx_cycle_counts_status ON cycle_counts (tenant_id, status);

-- ------------------------------------------------------------
-- cycle_count_lines
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS cycle_count_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    cycle_count_id uuid NOT NULL REFERENCES cycle_counts (id),
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    system_qty numeric(18,4) NOT NULL,
    counted_qty numeric(18,4) NOT NULL,
    variance_qty numeric(18,4) GENERATED ALWAYS AS (counted_qty - system_qty) STORED,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE cycle_count_lines IS 'One line per product in a physical stock count, comparing counted stock with system stock.';
CREATE INDEX IF NOT EXISTS idx_cycle_count_lines_tenant_id ON cycle_count_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_cycle_count_lines_cycle_count_id ON cycle_count_lines (cycle_count_id);
CREATE INDEX IF NOT EXISTS idx_cycle_count_lines_sku_id ON cycle_count_lines (sku_id);

-- ------------------------------------------------------------
-- reason_codes
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS reason_codes (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    code text NOT NULL,
    category text NOT NULL CHECK (category IN ('RETURN', 'ADJUSTMENT', 'SCRAP', 'DAMAGE')),
    description text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE reason_codes IS 'Reason codes used on returns, adjustments, scrap and damage so every stock change has a stated reason.';
CREATE INDEX IF NOT EXISTS idx_reason_codes_tenant_id ON reason_codes (tenant_id);
CREATE INDEX IF NOT EXISTS idx_reason_codes_category ON reason_codes (tenant_id, category);

-- ------------------------------------------------------------
-- outbox_events (transactional outbox for reliable event publishing)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS outbox_events (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    aggregate_type text NOT NULL,
    aggregate_id uuid NOT NULL,
    event_type text NOT NULL,
    payload jsonb NOT NULL,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    published_at timestamptz,
    status text NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'PUBLISHED', 'FAILED'))
);
COMMENT ON TABLE outbox_events IS 'Outbox for reliable events. A relay publishes pending rows to the event bus.';
CREATE INDEX IF NOT EXISTS idx_outbox_events_tenant_id ON outbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_outbox_events_status ON outbox_events (tenant_id, status, occurred_at);

-- ------------------------------------------------------------
-- inbox_events (inbox for idempotent event consumption)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inbox_events (
    event_id text PRIMARY KEY,
    tenant_id uuid NOT NULL,
    received_at timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz,
    status text NOT NULL DEFAULT 'RECEIVED' CHECK (status IN ('RECEIVED', 'PROCESSED', 'FAILED'))
);
COMMENT ON TABLE inbox_events IS 'Inbox of events received from other services. An event id is processed only once.';
CREATE INDEX IF NOT EXISTS idx_inbox_events_tenant_id ON inbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_inbox_events_status ON inbox_events (tenant_id, status);

-- ============================================================
-- Slice 8 (2026-12-20) inventory depth — run once on existing DBs.
-- Fresh DBs: this block is part of the file. ALTERs are idempotent-ish
-- (IF NOT EXISTS); new tables CREATE IF NOT EXISTS.
-- ============================================================
ALTER TABLE stock_balances ADD COLUMN IF NOT EXISTS in_transit_qty numeric(18,4) NOT NULL DEFAULT 0;
ALTER TABLE stock_allocations DROP CONSTRAINT IF EXISTS stock_allocations_status_check;
ALTER TABLE stock_allocations ADD CONSTRAINT stock_allocations_status_check
    CHECK (status IN ('DRAFT','APPROVED','COMPLETED','CANCELLED','DISPATCHED','PARTIALLY_RECEIVED','RECEIVED'));
ALTER TABLE stock_allocations ADD COLUMN IF NOT EXISTS qty_dispatched numeric(18,4) NOT NULL DEFAULT 0;
ALTER TABLE stock_allocations ADD COLUMN IF NOT EXISTS qty_received numeric(18,4) NOT NULL DEFAULT 0;
ALTER TABLE stock_allocations ADD COLUMN IF NOT EXISTS variance_qty numeric(18,4) NOT NULL DEFAULT 0;
ALTER TABLE stock_allocations ADD COLUMN IF NOT EXISTS dispatched_at timestamptz;
ALTER TABLE stock_allocations ADD COLUMN IF NOT EXISTS received_at timestamptz;
ALTER TABLE stock_reservations ADD COLUMN IF NOT EXISTS qty_released numeric(18,4) NOT NULL DEFAULT 0;
ALTER TABLE stock_adjustments ADD COLUMN IF NOT EXISTS batch_id uuid;
ALTER TABLE cycle_counts ADD COLUMN IF NOT EXISTS posted_by uuid;
ALTER TABLE cycle_count_lines ADD COLUMN IF NOT EXISTS batch_id uuid;
ALTER TABLE cycle_count_lines ADD COLUMN IF NOT EXISTS recount_count integer NOT NULL DEFAULT 0;

CREATE TABLE IF NOT EXISTS batch_balances (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, sku_id uuid NOT NULL, store_id uuid NOT NULL, batch_id uuid NOT NULL,
    qty numeric(18,4) NOT NULL DEFAULT 0 CHECK (qty >= 0),
    quarantined_qty numeric(18,4) NOT NULL DEFAULT 0 CHECK (quarantined_qty >= 0 AND quarantined_qty <= qty),
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, sku_id, store_id, batch_id)
);
CREATE INDEX IF NOT EXISTS idx_batch_balances_batch ON batch_balances (batch_id);
-- Backfill batch balances from batch-tagged ledger (net IN/TRANSFER_IN - OUT/TRANSFER_OUT +/- ADJUSTMENT qty sign unknown: adjustments excluded, verify manually).
INSERT INTO batch_balances (tenant_id, sku_id, store_id, batch_id, qty)
SELECT tenant_id, sku_id, store_id, batch_id,
       SUM(CASE WHEN movement_type IN ('IN','TRANSFER_IN') THEN qty ELSE -qty END)
FROM inventory_ledger WHERE batch_id IS NOT NULL AND movement_type <> 'ADJUSTMENT'
GROUP BY tenant_id, sku_id, store_id, batch_id
HAVING SUM(CASE WHEN movement_type IN ('IN','TRANSFER_IN') THEN qty ELSE -qty END) > 0
ON CONFLICT (tenant_id, sku_id, store_id, batch_id) DO NOTHING;

CREATE TABLE IF NOT EXISTS stock_valuations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, sku_id uuid NOT NULL, store_id uuid NOT NULL,
    qty_on_hand numeric(18,4) NOT NULL DEFAULT 0,
    weighted_average_cost numeric(18,4) NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, sku_id, store_id)
);
CREATE TABLE IF NOT EXISTS cogs_snapshots (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, sku_id uuid NOT NULL, store_id uuid NOT NULL,
    document_type text NOT NULL, document_id uuid NOT NULL,
    qty numeric(18,4) NOT NULL, unit_cost numeric(18,4) NOT NULL, amount numeric(18,4) NOT NULL,
    cost_known boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS idx_cogs_snapshots_sku_store ON cogs_snapshots (sku_id, store_id);
CREATE TABLE IF NOT EXISTS allocation_policies (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, channel text NOT NULL, store_id uuid,
    channel_priority integer NOT NULL DEFAULT 1,
    safety_stock_qty numeric(18,4) NOT NULL DEFAULT 0,
    allow_over_allocation boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_allocation_policies_tenant_channel ON allocation_policies (tenant_id, channel, store_id);

-- ============================================================
-- Slice 11 (2026-12-20) industry stock policies as config (S-E9.11).
-- Idempotent; run once on existing DBs.
-- ============================================================
SET search_path TO inventory;
CREATE TABLE IF NOT EXISTS sku_stock_policies (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid, batch_tracked boolean NOT NULL DEFAULT true,
    serial_tracked boolean NOT NULL DEFAULT false,
    pick_policy text NOT NULL DEFAULT 'FEFO' CHECK (pick_policy IN ('FEFO','FIFO','LIFO')),
    expiry_alert_days integer NOT NULL DEFAULT 30, expiry_block_sale boolean NOT NULL DEFAULT true,
    recall_trace_enabled boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_sku_stock_policies ON sku_stock_policies (tenant_id, sku_id);

-- ============================================================
-- Slice C (2026-12-26) serial tracking register. Idempotent;
-- run once on existing DBs.
-- ============================================================
SET search_path TO inventory;
CREATE TABLE IF NOT EXISTS serial_units (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL,
    serial_number text NOT NULL,
    store_id uuid, batch_id uuid, location_id uuid,
    status text NOT NULL DEFAULT 'IN_STOCK'
        CHECK (status IN ('IN_STOCK','RESERVED','SOLD','RETURNED','QUARANTINE','SCRAPPED')),
    reference text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, serial_number)
);
CREATE INDEX IF NOT EXISTS idx_serial_units_sku_status
    ON serial_units (tenant_id, sku_id, status);
CREATE INDEX IF NOT EXISTS idx_serial_units_store_status
    ON serial_units (tenant_id, store_id, status);
