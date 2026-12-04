-- ============================================================================
-- Service: GST & Reconciliation
-- Module: GST & Reconciliation (Module 13 / D9 Phase 6)
-- Database: anaya_gst
-- Source docs: D1 Domain Overview (India GST as configurable compliance:
--   GSTIN, HSN, CGST/SGST/IGST, e-invoicing, e-way bill), D5 Data Model,
--   R4 Settle/Analyze/Learn (Finance & Reconciliation F01-F10),
--   D9 Roadmap (RQ-28-RQ-31).
-- Ginesys: Unknown — to verify.
-- Conventions: snake_case, plural table names; PK id uuid DEFAULT
--   gen_random_uuid(); money numeric(18,2); quantities numeric(18,4);
--   rates numeric(5,2); timestamps timestamptz. Foreign keys only within
--   this file. Cross-service references are plain uuid columns.
-- ============================================================================

CREATE SCHEMA IF NOT EXISTS gst;
SET search_path TO gst;

-- ---------------------------------------------------------------------------
-- gst_filings: GST return filings per period.
-- -- TO CONFIRM: GST slab rates and HSN codes come from the master-data
--    freeze; nothing is seeded here.
-- ---------------------------------------------------------------------------
CREATE TABLE gst_filings (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    return_type text NOT NULL CHECK (return_type IN ('GSTR1', 'GSTR3B')),
    period text NOT NULL,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'FILED')),
    filed_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, return_type, period)
);
COMMENT ON TABLE gst_filings IS 'GST return filings per period, for example GSTR-1 and GSTR-3B.';

CREATE INDEX idx_gst_filings_tenant_id ON gst_filings (tenant_id);

-- ---------------------------------------------------------------------------
-- e_invoices: e-invoice records (invoice lives in the sales service;
-- no FK across services).
-- ---------------------------------------------------------------------------
CREATE TABLE e_invoices (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    invoice_id uuid NOT NULL, -- references sales.invoices, no FK across services
    irn text,
    ack_number text,
    ack_date timestamptz,
    status text NOT NULL DEFAULT 'GENERATED' CHECK (status IN ('GENERATED', 'CANCELLED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, irn)
);
COMMENT ON TABLE e_invoices IS 'E-invoice records with IRN and acknowledgement details.';

CREATE INDEX idx_e_invoices_tenant_id ON e_invoices (tenant_id);
CREATE INDEX idx_e_invoices_invoice_id ON e_invoices (invoice_id);

-- ---------------------------------------------------------------------------
-- e_way_bills: e-way bills for goods movement.
-- ---------------------------------------------------------------------------
CREATE TABLE e_way_bills (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    document_type text NOT NULL,
    document_id uuid NOT NULL,
    ewb_number text,
    valid_from timestamptz,
    valid_to timestamptz,
    status text NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'EXPIRED', 'CANCELLED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, ewb_number)
);
COMMENT ON TABLE e_way_bills IS 'E-way bills for goods movement, with validity window.';

CREATE INDEX idx_e_way_bills_tenant_id ON e_way_bills (tenant_id);
CREATE INDEX idx_e_way_bills_document_id ON e_way_bills (document_id);

-- ---------------------------------------------------------------------------
-- gst_ledger_entries: GST amounts per document (CGST/SGST/IGST and ITC).
-- ---------------------------------------------------------------------------
CREATE TABLE gst_ledger_entries (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    document_id uuid NOT NULL,
    document_type text NOT NULL,
    cgst numeric(18,2) NOT NULL DEFAULT 0,
    sgst numeric(18,2) NOT NULL DEFAULT 0,
    igst numeric(18,2) NOT NULL DEFAULT 0,
    itc_claimed numeric(18,2) NOT NULL DEFAULT 0,
    period text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE gst_ledger_entries IS 'GST amounts per document: CGST, SGST, IGST and ITC claimed.';

CREATE INDEX idx_gst_ledger_entries_tenant_id ON gst_ledger_entries (tenant_id);
CREATE INDEX idx_gst_ledger_entries_document_id ON gst_ledger_entries (document_id);

-- ---------------------------------------------------------------------------
-- itc_claims: input tax credit claims against supplier invoices
-- (supplier invoice lives in the procurement service; no FK across
-- services).
-- ---------------------------------------------------------------------------
CREATE TABLE itc_claims (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    supplier_invoice_id uuid NOT NULL, -- references procurement.supplier_invoices, no FK across services
    itc_amount numeric(18,2) NOT NULL,
    status text NOT NULL DEFAULT 'CLAIMED' CHECK (status IN ('CLAIMED', 'REVERSED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE itc_claims IS 'Input tax credit claims against supplier invoices.';

CREATE INDEX idx_itc_claims_tenant_id ON itc_claims (tenant_id);
CREATE INDEX idx_itc_claims_supplier_invoice_id ON itc_claims (supplier_invoice_id);

-- ---------------------------------------------------------------------------
-- reconciliations: bank, GST and stock reconciliation runs.
-- ---------------------------------------------------------------------------
CREATE TABLE reconciliations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    recon_type text NOT NULL CHECK (recon_type IN ('BANK', 'GST', 'STOCK')),
    period text NOT NULL,
    status text NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN', 'MATCHED', 'DIFFERENCE')),
    difference_amount numeric(18,2) NOT NULL DEFAULT 0,
    resolved_by uuid,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE reconciliations IS 'Reconciliation runs for bank, GST and stock, with any difference.';

CREATE INDEX idx_reconciliations_tenant_id ON reconciliations (tenant_id);

-- ---------------------------------------------------------------------------
-- outbox_events: transactional outbox; events published to other services.
-- ---------------------------------------------------------------------------
CREATE TABLE outbox_events (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    aggregate_type text NOT NULL,
    aggregate_id uuid NOT NULL,
    event_type text NOT NULL,
    payload jsonb NOT NULL,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    published_at timestamptz,
    status text NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'PUBLISHED', 'FAILED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE outbox_events IS 'Events this service publishes to other services.';

CREATE INDEX idx_outbox_events_tenant_id ON outbox_events (tenant_id);
CREATE INDEX idx_outbox_events_status ON outbox_events (status);

-- ---------------------------------------------------------------------------
-- inbox_events: received events, processed exactly once.
-- ---------------------------------------------------------------------------
CREATE TABLE inbox_events (
    event_id text PRIMARY KEY,
    tenant_id uuid NOT NULL,
    aggregate_type text,
    aggregate_id uuid,
    event_type text,
    payload jsonb,
    received_at timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz,
    status text CHECK (status IN ('RECEIVED', 'PROCESSED', 'FAILED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE inbox_events IS 'Events received from other services, processed exactly once.';

CREATE INDEX idx_inbox_events_tenant_id ON inbox_events (tenant_id);
CREATE INDEX idx_inbox_events_status ON inbox_events (status);
