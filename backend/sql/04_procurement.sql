-- ============================================================
-- Anaya Platform — Backend Framework
-- Service: Procurement (04)
-- Module: Procurement
-- Database: anaya_procurement (PostgreSQL 16)
-- Sources: D2/D3 module & process matrices, D5 data model,
--          R1 re-baseline, R3 allocate/sell/fulfil,
--          M01 freeze draft (retail masters)
-- Ginesys: Unknown — to verify
-- Notes:
--   * One database per service. No foreign keys across services;
--     cross-service references are plain uuid columns (see comments).
--   * Money = numeric(18,2); quantities = numeric(18,4).
--   * Every table is tenant-scoped (tenant_id).
--   * DDL only — no seed data in this file.
-- ============================================================

CREATE SCHEMA IF NOT EXISTS procurement;
SET search_path TO procurement;

-- ------------------------------------------------------------
-- suppliers
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS suppliers (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    code text NOT NULL,
    name text NOT NULL,
    gstin text,
    contact jsonb,
    payment_terms text,
    status text NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'INACTIVE')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE suppliers IS 'Suppliers a store can buy from. Only Anaya Wholesale is named in the sources so far.';
-- TO CONFIRM: Supplier 2/3 names; only Anaya Wholesale named in sources
CREATE INDEX IF NOT EXISTS idx_suppliers_tenant_id ON suppliers (tenant_id);

-- ------------------------------------------------------------
-- purchase_orders
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS purchase_orders (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    po_number text NOT NULL UNIQUE,
    supplier_id uuid NOT NULL REFERENCES suppliers (id),
    store_id uuid NOT NULL, -- references identity.stores, no FK across services
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'SENT', 'PARTIALLY_RECEIVED', 'RECEIVED', 'CLOSED', 'CANCELLED')),
    order_date date NOT NULL,
    expected_date date,
    total_amount numeric(18,2) NOT NULL DEFAULT 0,
    approved_by uuid,
    idempotency_key text UNIQUE,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE purchase_orders IS 'Purchase orders raised against a supplier for a store.';
CREATE INDEX IF NOT EXISTS idx_purchase_orders_tenant_id ON purchase_orders (tenant_id);
CREATE INDEX IF NOT EXISTS idx_purchase_orders_supplier_id ON purchase_orders (supplier_id);
CREATE INDEX IF NOT EXISTS idx_purchase_orders_status ON purchase_orders (tenant_id, status);

-- ------------------------------------------------------------
-- purchase_order_lines
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS purchase_order_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    po_id uuid NOT NULL REFERENCES purchase_orders (id),
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    uom_id uuid, -- references catalog.uoms, no FK across services
    qty_ordered numeric(18,4) NOT NULL,
    qty_received numeric(18,4) NOT NULL DEFAULT 0,
    unit_cost numeric(18,2) NOT NULL,
    line_total numeric(18,2) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE purchase_order_lines IS 'One line per product on a purchase order, with ordered and received quantities.';
CREATE INDEX IF NOT EXISTS idx_purchase_order_lines_tenant_id ON purchase_order_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_purchase_order_lines_po_id ON purchase_order_lines (po_id);
CREATE INDEX IF NOT EXISTS idx_purchase_order_lines_sku_id ON purchase_order_lines (sku_id);

-- ------------------------------------------------------------
-- goods_receipts
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS goods_receipts (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    grn_number text NOT NULL UNIQUE,
    po_id uuid NOT NULL REFERENCES purchase_orders (id),
    store_id uuid NOT NULL, -- references identity.stores, no FK across services
    received_date date NOT NULL,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'QC_PENDING', 'POSTED', 'REJECTED')),
    idempotency_key text UNIQUE,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE goods_receipts IS 'Goods receipt notes recording stock received against a purchase order.';
CREATE INDEX IF NOT EXISTS idx_goods_receipts_tenant_id ON goods_receipts (tenant_id);
CREATE INDEX IF NOT EXISTS idx_goods_receipts_po_id ON goods_receipts (po_id);
CREATE INDEX IF NOT EXISTS idx_goods_receipts_status ON goods_receipts (tenant_id, status);

-- ------------------------------------------------------------
-- goods_receipt_lines
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS goods_receipt_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    grn_id uuid NOT NULL REFERENCES goods_receipts (id),
    po_line_id uuid NOT NULL REFERENCES purchase_order_lines (id),
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    qty_received numeric(18,4) NOT NULL,
    qty_accepted numeric(18,4) NOT NULL,
    qty_rejected numeric(18,4) NOT NULL DEFAULT 0,
    batch_id uuid, -- references inventory.batches, no FK across services
    qc_status text NOT NULL DEFAULT 'PENDING' CHECK (qc_status IN ('PENDING', 'PASS', 'FAIL')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE goods_receipt_lines IS 'One line per product on a goods receipt, with accepted and rejected quantities after quality check.';
CREATE INDEX IF NOT EXISTS idx_goods_receipt_lines_tenant_id ON goods_receipt_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_goods_receipt_lines_grn_id ON goods_receipt_lines (grn_id);
CREATE INDEX IF NOT EXISTS idx_goods_receipt_lines_po_line_id ON goods_receipt_lines (po_line_id);

-- ------------------------------------------------------------
-- supplier_invoices
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS supplier_invoices (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    invoice_number text NOT NULL,
    supplier_id uuid NOT NULL REFERENCES suppliers (id),
    po_id uuid REFERENCES purchase_orders (id),
    invoice_date date NOT NULL,
    amount numeric(18,2) NOT NULL,
    tax_amount numeric(18,2) NOT NULL DEFAULT 0,
    status text NOT NULL DEFAULT 'RECEIVED' CHECK (status IN ('RECEIVED', 'MATCHED', 'MISMATCHED', 'APPROVED', 'PAID')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, invoice_number)
);
COMMENT ON TABLE supplier_invoices IS 'Invoices received from suppliers, matched against purchase orders and goods receipts before payment.';
CREATE INDEX IF NOT EXISTS idx_supplier_invoices_tenant_id ON supplier_invoices (tenant_id);
CREATE INDEX IF NOT EXISTS idx_supplier_invoices_supplier_id ON supplier_invoices (supplier_id);
CREATE INDEX IF NOT EXISTS idx_supplier_invoices_po_id ON supplier_invoices (po_id);
CREATE INDEX IF NOT EXISTS idx_supplier_invoices_status ON supplier_invoices (tenant_id, status);

-- ------------------------------------------------------------
-- three_way_matches
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS three_way_matches (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    po_id uuid NOT NULL REFERENCES purchase_orders (id),
    grn_id uuid NOT NULL REFERENCES goods_receipts (id),
    invoice_id uuid NOT NULL REFERENCES supplier_invoices (id),
    status text NOT NULL DEFAULT 'MATCHED' CHECK (status IN ('MATCHED', 'MISMATCH')),
    variance_amount numeric(18,2) NOT NULL DEFAULT 0,
    resolved_by uuid,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, po_id, grn_id, invoice_id)
);
COMMENT ON TABLE three_way_matches IS 'Result of matching a purchase order, goods receipt and supplier invoice. A mismatch blocks payment until a person resolves it.';
CREATE INDEX IF NOT EXISTS idx_three_way_matches_tenant_id ON three_way_matches (tenant_id);
CREATE INDEX IF NOT EXISTS idx_three_way_matches_po_id ON three_way_matches (po_id);
CREATE INDEX IF NOT EXISTS idx_three_way_matches_invoice_id ON three_way_matches (invoice_id);

-- ------------------------------------------------------------
-- supplier_returns
-- store_id is copied from the GRN at create (integration pass §8 L11,
-- 2026-12-19): the returned goods leave exactly the store the GRN posted
-- them into, and ProcurementSupplierReturnCompleted carries it so
-- Inventory posts the stock out of that store.
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS supplier_returns (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    grn_id uuid NOT NULL REFERENCES goods_receipts (id),
    store_id uuid NOT NULL, -- references identity.stores, no FK across services; copied from the GRN
    sku_id uuid NOT NULL, -- references catalog.skus, no FK across services
    qty numeric(18,4) NOT NULL,
    reason_code text NOT NULL,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'APPROVED', 'COMPLETED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE supplier_returns IS 'Goods sent back to a supplier, for example rejected stock from a goods receipt.';
CREATE INDEX IF NOT EXISTS idx_supplier_returns_tenant_id ON supplier_returns (tenant_id);
CREATE INDEX IF NOT EXISTS idx_supplier_returns_grn_id ON supplier_returns (grn_id);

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

-- Slice 12 (S-E10.14): supplier terms, price terms, match tolerance.
-- Duplicate-invoice guard rescoped to supplier + invoice number.
-- Idempotent block: run once on existing DBs.
SET search_path TO procurement;
ALTER TABLE suppliers ADD COLUMN IF NOT EXISTS lead_time_days integer;
ALTER TABLE suppliers ADD COLUMN IF NOT EXISTS moq numeric(18,4);
ALTER TABLE suppliers ADD COLUMN IF NOT EXISTS rating numeric(3,2);
ALTER TABLE suppliers ADD COLUMN IF NOT EXISTS payment_terms_days integer;
ALTER TABLE three_way_matches ADD COLUMN IF NOT EXISTS auto_matched boolean NOT NULL DEFAULT false;
ALTER TABLE three_way_matches ADD COLUMN IF NOT EXISTS tolerance_applied numeric(18,2);
CREATE TABLE IF NOT EXISTS supplier_price_terms (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, supplier_id uuid NOT NULL REFERENCES suppliers (id),
    sku_id uuid NOT NULL, unit_price numeric(18,2) NOT NULL, moq numeric(18,4),
    lead_time_days integer, effective_from date NOT NULL, effective_to date,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_price_terms_supplier_sku
    ON supplier_price_terms (tenant_id, supplier_id, sku_id);
CREATE TABLE IF NOT EXISTS match_tolerance_configs (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, amount_tolerance numeric(18,2) NOT NULL DEFAULT 0,
    percent_tolerance numeric(5,2) NOT NULL DEFAULT 0,
    tax_tolerance numeric(18,2) NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id));
DROP INDEX IF EXISTS procurement."IX_supplier_invoices_tenant_id_invoice_number";
DROP INDEX IF EXISTS procurement.idx_supplier_invoices_tenant_invoice;
CREATE UNIQUE INDEX IF NOT EXISTS uq_supplier_invoices_supplier_number
    ON supplier_invoices (tenant_id, supplier_id, invoice_number);
