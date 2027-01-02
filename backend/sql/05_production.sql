-- ============================================================
-- Anaya Platform — Backend Framework
-- Service: Production (05)
-- Module: Production / Manufacturing
-- Database: anaya_production (PostgreSQL 16)
-- Sources: D2/D3 module & process matrices, D5 data model,
--          R2 production (Module 17, Process Q, Process S),
--          M01 freeze draft (M01b production masters)
-- Ginesys: Unknown — to verify
-- Notes:
--   * One database per service. No foreign keys across services;
--     cross-service references are plain uuid columns (see comments).
--   * Money = numeric(18,2); quantities = numeric(18,4).
--   * Every table is tenant-scoped (tenant_id).
--   * DDL only — no seed data in this file.
-- ============================================================

CREATE SCHEMA IF NOT EXISTS production;
SET search_path TO production;

-- ------------------------------------------------------------
-- boms
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS boms (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    fg_sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    version integer NOT NULL DEFAULT 1,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'ACTIVE', 'ARCHIVED')),
    effective_from date,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    UNIQUE (tenant_id, fg_sku_id, version)
);
COMMENT ON TABLE boms IS 'Bill of materials for a finished product. The version column is the bill version, so there is no separate row version column.';
CREATE INDEX IF NOT EXISTS idx_boms_tenant_id ON boms (tenant_id);
CREATE INDEX IF NOT EXISTS idx_boms_fg_sku_id ON boms (fg_sku_id);

-- ------------------------------------------------------------
-- bom_lines
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS bom_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    bom_id uuid NOT NULL REFERENCES boms (id),
    raw_sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    uom_id uuid, -- references catalog.uoms, no FK across services
    qty_per_unit numeric(18,4) NOT NULL,
    scrap_pct numeric(5,2),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE bom_lines IS 'One line per raw material in a bill of materials, with the quantity needed for one finished unit.';
-- TO CONFIRM: Component A/B/C names, scrap %
CREATE INDEX IF NOT EXISTS idx_bom_lines_tenant_id ON bom_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_bom_lines_bom_id ON bom_lines (bom_id);
CREATE INDEX IF NOT EXISTS idx_bom_lines_raw_sku_id ON bom_lines (raw_sku_id);

-- ------------------------------------------------------------
-- work_centres
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS work_centres (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    code text NOT NULL,
    name text NOT NULL,
    capacity_per_day numeric(18,4),
    calendar jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE work_centres IS 'Work centres where manufacturing happens, with daily capacity and a working calendar.';
CREATE INDEX IF NOT EXISTS idx_work_centres_tenant_id ON work_centres (tenant_id);

-- ------------------------------------------------------------
-- work_orders
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS work_orders (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    wo_number text NOT NULL UNIQUE,
    bom_id uuid NOT NULL REFERENCES boms (id),
    fg_sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    store_id uuid NOT NULL, -- references identity.stores, no FK across services (added 2026-12-04: Inventory consumers need to know which store received the goods / issued the raw material)
    qty_planned numeric(18,4) NOT NULL,
    qty_produced numeric(18,4) NOT NULL DEFAULT 0,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'RELEASED', 'IN_PROGRESS', 'QC_PENDING', 'COMPLETED', 'CLOSED', 'CANCELLED')),
    planned_start timestamptz NOT NULL,
    planned_end timestamptz,
    idempotency_key text UNIQUE,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE work_orders IS 'Work orders to make a finished product from a bill of materials. Finished goods are received only after quality check.';
CREATE INDEX IF NOT EXISTS idx_work_orders_tenant_id ON work_orders (tenant_id);
CREATE INDEX IF NOT EXISTS idx_work_orders_bom_id ON work_orders (bom_id);
CREATE INDEX IF NOT EXISTS idx_work_orders_status ON work_orders (tenant_id, status);

-- ------------------------------------------------------------
-- raw_material_issues
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS raw_material_issues (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    wo_id uuid NOT NULL REFERENCES work_orders (id),
    raw_sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    qty_issued numeric(18,4) NOT NULL,
    issued_by uuid,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE raw_material_issues IS 'Raw materials issued from stock to a work order for manufacturing.';
CREATE INDEX IF NOT EXISTS idx_raw_material_issues_tenant_id ON raw_material_issues (tenant_id);
CREATE INDEX IF NOT EXISTS idx_raw_material_issues_wo_id ON raw_material_issues (wo_id);

-- ------------------------------------------------------------
-- production_receipts
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS production_receipts (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    wo_id uuid NOT NULL REFERENCES work_orders (id),
    fg_sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    qty_received numeric(18,4) NOT NULL,
    batch_id uuid, -- references inventory.batches, no FK across services
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE production_receipts IS 'Finished goods received into stock from a work order.';
CREATE INDEX IF NOT EXISTS idx_production_receipts_tenant_id ON production_receipts (tenant_id);
CREATE INDEX IF NOT EXISTS idx_production_receipts_wo_id ON production_receipts (wo_id);

-- ------------------------------------------------------------
-- qc_inspections
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS qc_inspections (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    reference_type text NOT NULL,
    reference_id uuid NOT NULL,
    inspector uuid,
    result text NOT NULL CHECK (result IN ('PASS', 'FAIL', 'HOLD')),
    remarks text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE qc_inspections IS 'Quality check results against a work order, goods receipt or other document. The reference is a plain id, not a foreign key.';
CREATE INDEX IF NOT EXISTS idx_qc_inspections_tenant_id ON qc_inspections (tenant_id);
CREATE INDEX IF NOT EXISTS idx_qc_inspections_reference ON qc_inspections (reference_type, reference_id);

-- ------------------------------------------------------------
-- by_products
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS by_products (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    wo_id uuid NOT NULL REFERENCES work_orders (id),
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    qty numeric(18,4) NOT NULL,
    disposal text NOT NULL CHECK (disposal IN ('RESTOCK', 'SCRAP', 'RETURN')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE by_products IS 'By-products made alongside the main finished product, with what happens to each one.';
CREATE INDEX IF NOT EXISTS idx_by_products_tenant_id ON by_products (tenant_id);
CREATE INDEX IF NOT EXISTS idx_by_products_wo_id ON by_products (wo_id);

-- ------------------------------------------------------------
-- scrap_records
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS scrap_records (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    wo_id uuid NOT NULL REFERENCES work_orders (id),
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    qty numeric(18,4) NOT NULL,
    reason_code text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE scrap_records IS 'Material scrapped during manufacturing, with a reason code for each record.';
CREATE INDEX IF NOT EXISTS idx_scrap_records_tenant_id ON scrap_records (tenant_id);
CREATE INDEX IF NOT EXISTS idx_scrap_records_wo_id ON scrap_records (wo_id);

-- ------------------------------------------------------------
-- subcontractors
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS subcontractors (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    supplier_id uuid NOT NULL, -- references procurement.suppliers, no FK across services
    capability text,
    status text NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'INACTIVE')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, supplier_id)
);
COMMENT ON TABLE subcontractors IS 'Suppliers who make goods on our behalf. A subcontractor must first exist as a supplier.';
-- TO CONFIRM (17.8): no subcontractor named in any source
CREATE INDEX IF NOT EXISTS idx_subcontractors_tenant_id ON subcontractors (tenant_id);
CREATE INDEX IF NOT EXISTS idx_subcontractors_supplier_id ON subcontractors (supplier_id);

-- ------------------------------------------------------------
-- subcontract_orders
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS subcontract_orders (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    subcontractor_id uuid NOT NULL REFERENCES subcontractors (id),
    wo_id uuid NOT NULL REFERENCES work_orders (id),
    qty numeric(18,4) NOT NULL,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'SENT', 'RECEIVED', 'CLOSED', 'CANCELLED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE subcontract_orders IS 'Orders sent to a subcontractor to make goods against a work order.';
CREATE INDEX IF NOT EXISTS idx_subcontract_orders_tenant_id ON subcontract_orders (tenant_id);
CREATE INDEX IF NOT EXISTS idx_subcontract_orders_subcontractor_id ON subcontract_orders (subcontractor_id);
CREATE INDEX IF NOT EXISTS idx_subcontract_orders_wo_id ON subcontract_orders (wo_id);

-- ------------------------------------------------------------
-- production_costs
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS production_costs (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    wo_id uuid NOT NULL UNIQUE REFERENCES work_orders (id),
    material_cost numeric(18,2) NOT NULL DEFAULT 0,
    labour_cost numeric(18,2) NOT NULL DEFAULT 0,
    overhead_cost numeric(18,2) NOT NULL DEFAULT 0,
    total_cost numeric(18,2) NOT NULL DEFAULT 0,
    costing_basis text NOT NULL DEFAULT 'WEIGHTED_AVERAGE',
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE production_costs IS 'Cost of one work order split into material, labour and overhead. One cost record per work order.';
-- G1: weighted-average valuation
CREATE INDEX IF NOT EXISTS idx_production_costs_tenant_id ON production_costs (tenant_id);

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

-- Slice 13 (S-E16.1-S-E16.4): routing/WIP, subcontract legs (17.8
-- unconfirmed, standard shape), production actuals. Run once on existing DBs.
SET search_path TO production;
CREATE TABLE IF NOT EXISTS routing_operations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, work_order_id uuid NOT NULL, sequence integer NOT NULL,
    work_centre_id uuid NOT NULL, operation_name text NOT NULL,
    standard_minutes_per_unit numeric(18,4) NOT NULL DEFAULT 0,
    qty_completed numeric(18,4) NOT NULL DEFAULT 0,
    qty_scrapped numeric(18,4) NOT NULL DEFAULT 0,
    status text NOT NULL DEFAULT 'PENDING'
        CHECK (status IN ('PENDING', 'IN_PROGRESS', 'COMPLETED', 'SKIPPED')),
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_routing_operations_wo ON routing_operations (tenant_id, work_order_id, sequence);
CREATE TABLE IF NOT EXISTS subcontract_legs (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, subcontract_order_id uuid NOT NULL,
    leg_kind text NOT NULL, sku_id uuid NOT NULL, store_id uuid NOT NULL,
    qty numeric(18,4) NOT NULL, challan_number text,
    job_work_charge numeric(18,2), gst_rate_pct numeric(5,2),
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_subcontract_legs_order ON subcontract_legs (tenant_id, subcontract_order_id);
CREATE TABLE IF NOT EXISTS production_actuals (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, work_order_id uuid NOT NULL, fg_sku_id uuid NOT NULL,
    period text NOT NULL, qty_produced numeric(18,4) NOT NULL,
    qty_scrapped numeric(18,4) NOT NULL DEFAULT 0, source_document_key text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, source_document_key)
);
