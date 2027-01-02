-- ============================================================
-- Anaya Platform — Backend Framework
-- Service: Warehouse (07)
-- Module: Warehouse Operations
-- Database: anaya_warehouse (PostgreSQL 16)
-- Sources: D2/D3 module & process matrices, D5 data model,
--          R1 re-baseline, R3 allocate/sell/fulfil (Process T),
--          M01 freeze draft (retail masters)
-- Ginesys: Unknown — to verify
-- Notes:
--   * One database per service. No foreign keys across services;
--     cross-service references are plain uuid columns (see comments).
--   * Money = numeric(18,2); quantities = numeric(18,4).
--   * Every table is tenant-scoped (tenant_id).
--   * DDL only — no seed data in this file.
-- ============================================================

CREATE SCHEMA IF NOT EXISTS warehouse;
SET search_path TO warehouse;

-- ------------------------------------------------------------
-- warehouses
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS warehouses (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    code text NOT NULL,
    name text NOT NULL,
    store_id uuid, -- references identity.stores, no FK across services
    address text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE warehouses IS 'Warehouses that hold stock for the stores they serve.';
CREATE INDEX IF NOT EXISTS idx_warehouses_tenant_id ON warehouses (tenant_id);

-- ------------------------------------------------------------
-- storage_locations
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS storage_locations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    warehouse_id uuid NOT NULL REFERENCES warehouses (id),
    code text NOT NULL,
    zone text,
    capacity numeric(18,4),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, warehouse_id, code)
);
COMMENT ON TABLE storage_locations IS 'Storage locations inside a warehouse, grouped by zone, where stock is kept.';
CREATE INDEX IF NOT EXISTS idx_storage_locations_tenant_id ON storage_locations (tenant_id);
CREATE INDEX IF NOT EXISTS idx_storage_locations_warehouse_id ON storage_locations (warehouse_id);

-- ------------------------------------------------------------
-- putaways
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS putaways (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    grn_id uuid NOT NULL, -- references procurement.goods_receipts, no FK across services
    warehouse_id uuid NOT NULL REFERENCES warehouses (id),
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'IN_PROGRESS', 'COMPLETED')),
    putaway_date date,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE putaways IS 'Putaway work to move received goods from the dock into storage locations.';
CREATE INDEX IF NOT EXISTS idx_putaways_tenant_id ON putaways (tenant_id);
CREATE INDEX IF NOT EXISTS idx_putaways_warehouse_id ON putaways (warehouse_id);
CREATE INDEX IF NOT EXISTS idx_putaways_grn_id ON putaways (grn_id);
CREATE INDEX IF NOT EXISTS idx_putaways_status ON putaways (tenant_id, status);

-- ------------------------------------------------------------
-- putaway_lines
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS putaway_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    putaway_id uuid NOT NULL REFERENCES putaways (id),
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    location_id uuid NOT NULL REFERENCES storage_locations (id),
    qty numeric(18,4) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE putaway_lines IS 'One line per product in a putaway, saying which storage location it goes to.';
CREATE INDEX IF NOT EXISTS idx_putaway_lines_tenant_id ON putaway_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_putaway_lines_putaway_id ON putaway_lines (putaway_id);
CREATE INDEX IF NOT EXISTS idx_putaway_lines_location_id ON putaway_lines (location_id);

-- ------------------------------------------------------------
-- picks
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS picks (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    order_id uuid NOT NULL, -- references sales.orders, no FK across services
    warehouse_id uuid NOT NULL REFERENCES warehouses (id),
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'IN_PROGRESS', 'COMPLETED', 'CANCELLED')),
    picker uuid,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE picks IS 'Picking work to collect ordered goods from storage locations for dispatch.';
CREATE INDEX IF NOT EXISTS idx_picks_tenant_id ON picks (tenant_id);
CREATE INDEX IF NOT EXISTS idx_picks_warehouse_id ON picks (warehouse_id);
CREATE INDEX IF NOT EXISTS idx_picks_order_id ON picks (order_id);
CREATE INDEX IF NOT EXISTS idx_picks_status ON picks (tenant_id, status);

-- ------------------------------------------------------------
-- pick_lines
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS pick_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    pick_id uuid NOT NULL REFERENCES picks (id),
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    location_id uuid NOT NULL REFERENCES storage_locations (id),
    qty_picked numeric(18,4) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE pick_lines IS 'One line per product in a pick, saying which storage location it was picked from.';
CREATE INDEX IF NOT EXISTS idx_pick_lines_tenant_id ON pick_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_pick_lines_pick_id ON pick_lines (pick_id);
CREATE INDEX IF NOT EXISTS idx_pick_lines_location_id ON pick_lines (location_id);

-- ------------------------------------------------------------
-- stock_transfers
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS stock_transfers (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    transfer_number text NOT NULL UNIQUE,
    from_store_id uuid NOT NULL, -- references identity.stores, no FK across services
    to_store_id uuid NOT NULL, -- references identity.stores, no FK across services
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'IN_TRANSIT', 'RECEIVED', 'CANCELLED')),
    idempotency_key text UNIQUE,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE stock_transfers IS 'Stock transfers between stores. Stock leaves the source only when the transfer is received at the destination.';
CREATE INDEX IF NOT EXISTS idx_stock_transfers_tenant_id ON stock_transfers (tenant_id);
CREATE INDEX IF NOT EXISTS idx_stock_transfers_status ON stock_transfers (tenant_id, status);

-- ------------------------------------------------------------
-- stock_transfer_lines
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS stock_transfer_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    transfer_id uuid NOT NULL REFERENCES stock_transfers (id),
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    qty numeric(18,4) NOT NULL,
    qty_received numeric(18,4) NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE stock_transfer_lines IS 'One line per product in a stock transfer, with sent and received quantities.';
CREATE INDEX IF NOT EXISTS idx_stock_transfer_lines_tenant_id ON stock_transfer_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_stock_transfer_lines_transfer_id ON stock_transfer_lines (transfer_id);
CREATE INDEX IF NOT EXISTS idx_stock_transfer_lines_sku_id ON stock_transfer_lines (sku_id);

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

-- Slice 7 (S-E6.5): pick-line ordered qty (short-pick visibility) +
-- tote/carton identity. Existing databases: run once.
ALTER TABLE pick_lines ADD COLUMN IF NOT EXISTS qty_ordered numeric(18,4);
ALTER TABLE pick_lines ADD COLUMN IF NOT EXISTS carton_code text;

-- Slice 8 (2026-12-20): location balances + short-pick exceptions. Run once on existing DBs.
CREATE TABLE IF NOT EXISTS location_balances (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, warehouse_id uuid NOT NULL, location_id uuid NOT NULL, sku_id uuid NOT NULL,
    qty numeric(18,4) NOT NULL DEFAULT 0 CHECK (qty >= 0),
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, warehouse_id, location_id, sku_id)
);
CREATE TABLE IF NOT EXISTS short_pick_exceptions (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, pick_id uuid NOT NULL, sku_id uuid NOT NULL, location_id uuid NOT NULL,
    qty_ordered numeric(18,4) NOT NULL, qty_picked numeric(18,4) NOT NULL,
    status text NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN','RESOLVED')),
    resolution text,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_short_pick_exceptions_status ON short_pick_exceptions (tenant_id, status);

-- ============================================================
-- Slice C (2026-12-26) bin hierarchy: parent + kind on storage
-- locations (ZONE > AISLE > RACK > SHELF > BIN). Idempotent;
-- run once on existing DBs.
-- ============================================================
SET search_path TO warehouse;
ALTER TABLE storage_locations ADD COLUMN IF NOT EXISTS parent_location_id uuid
    REFERENCES storage_locations (id);
ALTER TABLE storage_locations ADD COLUMN IF NOT EXISTS kind text NOT NULL DEFAULT 'BIN'
    CHECK (kind IN ('ZONE','AISLE','RACK','SHELF','BIN'));
CREATE INDEX IF NOT EXISTS idx_storage_locations_parent
    ON storage_locations (tenant_id, parent_location_id);
