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
CREATE TABLE IF NOT EXISTS gst_filings (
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

CREATE INDEX IF NOT EXISTS idx_gst_filings_tenant_id ON gst_filings (tenant_id);

-- ---------------------------------------------------------------------------
-- e_invoices: e-invoice records (invoice lives in the sales service;
-- no FK across services).
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS e_invoices (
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

CREATE INDEX IF NOT EXISTS idx_e_invoices_tenant_id ON e_invoices (tenant_id);
CREATE INDEX IF NOT EXISTS idx_e_invoices_invoice_id ON e_invoices (invoice_id);

-- ---------------------------------------------------------------------------
-- e_way_bills: e-way bills for goods movement.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS e_way_bills (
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

CREATE INDEX IF NOT EXISTS idx_e_way_bills_tenant_id ON e_way_bills (tenant_id);
CREATE INDEX IF NOT EXISTS idx_e_way_bills_document_id ON e_way_bills (document_id);

-- ---------------------------------------------------------------------------
-- gst_ledger_entries: GST amounts per document (CGST/SGST/IGST and ITC).
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS gst_ledger_entries (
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

CREATE INDEX IF NOT EXISTS idx_gst_ledger_entries_tenant_id ON gst_ledger_entries (tenant_id);
CREATE INDEX IF NOT EXISTS idx_gst_ledger_entries_document_id ON gst_ledger_entries (document_id);

-- ---------------------------------------------------------------------------
-- itc_claims: input tax credit claims against supplier invoices
-- (supplier invoice lives in the procurement service; no FK across
-- services).
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS itc_claims (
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

CREATE INDEX IF NOT EXISTS idx_itc_claims_tenant_id ON itc_claims (tenant_id);
CREATE INDEX IF NOT EXISTS idx_itc_claims_supplier_invoice_id ON itc_claims (supplier_invoice_id);

-- ---------------------------------------------------------------------------
-- reconciliations: bank, GST and stock reconciliation runs.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS reconciliations (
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

CREATE INDEX IF NOT EXISTS idx_reconciliations_tenant_id ON reconciliations (tenant_id);

-- ---------------------------------------------------------------------------
-- outbox_events: transactional outbox; events published to other services.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS outbox_events (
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

CREATE INDEX IF NOT EXISTS idx_outbox_events_tenant_id ON outbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_outbox_events_status ON outbox_events (status);

-- ---------------------------------------------------------------------------
-- inbox_events: received events, processed exactly once.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inbox_events (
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

CREATE INDEX IF NOT EXISTS idx_inbox_events_tenant_id ON inbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_inbox_events_status ON inbox_events (status);

-- ============================================================================
-- Slice 12 (S-E10.6-S-E10.9): ledger auto-posting snapshot fields,
-- registrations, HSN lines, credit notes, GSTR-2B lines, ITC mismatch
-- cases, filing generation/ARN, e-invoice/e-way placeholder queue.
-- Idempotent block: run once on existing DBs.
-- ============================================================================
SET search_path TO gst;

ALTER TABLE gst_filings ADD COLUMN IF NOT EXISTS summary_json jsonb;
ALTER TABLE gst_filings ADD COLUMN IF NOT EXISTS validation_errors_json jsonb;
ALTER TABLE gst_filings ADD COLUMN IF NOT EXISTS arn text;
ALTER TABLE gst_filings ADD COLUMN IF NOT EXISTS generated_at timestamptz;
ALTER TABLE gst_filings ADD COLUMN IF NOT EXISTS registration_gstin text;
ALTER TABLE e_invoices ADD COLUMN IF NOT EXISTS provider_status text NOT NULL DEFAULT 'NOT_CONFIGURED';
ALTER TABLE e_invoices ADD COLUMN IF NOT EXISTS retry_count integer NOT NULL DEFAULT 0;
ALTER TABLE e_invoices ADD COLUMN IF NOT EXISTS cancel_deadline timestamptz;
ALTER TABLE e_invoices ADD COLUMN IF NOT EXISTS payload_json jsonb;
ALTER TABLE e_invoices ADD COLUMN IF NOT EXISTS provider_error text;
ALTER TABLE e_way_bills ADD COLUMN IF NOT EXISTS provider_status text NOT NULL DEFAULT 'NOT_CONFIGURED';
ALTER TABLE e_way_bills ADD COLUMN IF NOT EXISTS retry_count integer NOT NULL DEFAULT 0;
ALTER TABLE e_way_bills ADD COLUMN IF NOT EXISTS cancel_deadline timestamptz;
ALTER TABLE e_way_bills ADD COLUMN IF NOT EXISTS payload_json jsonb;
ALTER TABLE e_way_bills ADD COLUMN IF NOT EXISTS provider_error text;
ALTER TABLE gst_ledger_entries ADD COLUMN IF NOT EXISTS direction text NOT NULL DEFAULT 'OUTPUT';
ALTER TABLE gst_ledger_entries ADD COLUMN IF NOT EXISTS taxable_value numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE gst_ledger_entries ADD COLUMN IF NOT EXISTS cess numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE gst_ledger_entries ADD COLUMN IF NOT EXISTS document_number text;
ALTER TABLE gst_ledger_entries ADD COLUMN IF NOT EXISTS place_of_supply text;
ALTER TABLE gst_ledger_entries ADD COLUMN IF NOT EXISTS counterparty_gstin text;
ALTER TABLE gst_ledger_entries ADD COLUMN IF NOT EXISTS registration_gstin text;
ALTER TABLE gst_ledger_entries ADD COLUMN IF NOT EXISTS scheme text NOT NULL DEFAULT 'REGULAR';
ALTER TABLE gst_ledger_entries ADD COLUMN IF NOT EXISTS source_key text;
CREATE UNIQUE INDEX IF NOT EXISTS uq_gst_ledger_source_key
    ON gst_ledger_entries (tenant_id, source_key) WHERE source_key IS NOT NULL;
CREATE INDEX IF NOT EXISTS idx_gst_ledger_period_dir
    ON gst_ledger_entries (tenant_id, period, direction);
ALTER TABLE itc_claims ADD COLUMN IF NOT EXISTS supplier_gstin text;
ALTER TABLE itc_claims ADD COLUMN IF NOT EXISTS invoice_number text;
ALTER TABLE itc_claims ADD COLUMN IF NOT EXISTS invoice_date date;
ALTER TABLE itc_claims ADD COLUMN IF NOT EXISTS cgst numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE itc_claims ADD COLUMN IF NOT EXISTS sgst numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE itc_claims ADD COLUMN IF NOT EXISTS igst numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE itc_claims ADD COLUMN IF NOT EXISTS eligibility text NOT NULL DEFAULT 'ELIGIBLE';
ALTER TABLE itc_claims ADD COLUMN IF NOT EXISTS reversal_reason text;
ALTER TABLE itc_claims ADD COLUMN IF NOT EXISTS period text NOT NULL DEFAULT '';

CREATE TABLE IF NOT EXISTS gst_registrations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, gstin text NOT NULL, state_code text NOT NULL,
    legal_name text NOT NULL,
    scheme text NOT NULL DEFAULT 'REGULAR' CHECK (scheme IN ('REGULAR','COMPOSITION')),
    status text NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE','INACTIVE')),
    effective_from date NOT NULL, effective_to date, is_primary boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, gstin));
CREATE TABLE IF NOT EXISTS gst_ledger_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, ledger_entry_id uuid NOT NULL REFERENCES gst_ledger_entries (id),
    hsn_code text, tax_rate numeric(5,2) NOT NULL DEFAULT 0, qty numeric(18,4) NOT NULL DEFAULT 0,
    taxable_value numeric(18,2) NOT NULL DEFAULT 0, cgst numeric(18,2) NOT NULL DEFAULT 0,
    sgst numeric(18,2) NOT NULL DEFAULT 0, igst numeric(18,2) NOT NULL DEFAULT 0,
    cess numeric(18,2) NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_gst_ledger_lines_entry ON gst_ledger_lines (ledger_entry_id);
CREATE TABLE IF NOT EXISTS gst_credit_notes (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, credit_note_number text NOT NULL,
    return_id uuid NOT NULL, refund_id uuid NOT NULL,
    taxable_value numeric(18,2) NOT NULL, cgst numeric(18,2) NOT NULL DEFAULT 0,
    sgst numeric(18,2) NOT NULL DEFAULT 0, igst numeric(18,2) NOT NULL DEFAULT 0,
    cess numeric(18,2) NOT NULL DEFAULT 0, period text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, refund_id), UNIQUE (tenant_id, credit_note_number));
CREATE TABLE IF NOT EXISTS gstr2b_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, period text NOT NULL, supplier_gstin text NOT NULL,
    invoice_number text NOT NULL, invoice_date date NOT NULL,
    taxable_value numeric(18,2) NOT NULL DEFAULT 0, cgst numeric(18,2) NOT NULL DEFAULT 0,
    sgst numeric(18,2) NOT NULL DEFAULT 0, igst numeric(18,2) NOT NULL DEFAULT 0,
    cess numeric(18,2) NOT NULL DEFAULT 0,
    status text NOT NULL DEFAULT 'UNMATCHED' CHECK (status IN ('UNMATCHED','MATCHED','MISMATCH')),
    matched_itc_claim_id uuid, import_key text,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE UNIQUE INDEX IF NOT EXISTS uq_gstr2b_import_key
    ON gstr2b_lines (tenant_id, import_key) WHERE import_key IS NOT NULL;
CREATE TABLE IF NOT EXISTS itc_mismatch_cases (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, itc_claim_id uuid, gstr2b_line_id uuid,
    supplier_gstin text NOT NULL, invoice_number text NOT NULL,
    difference_amount numeric(18,2) NOT NULL, reason text NOT NULL,
    status text NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN','RESOLVED','ACCEPTED')),
    resolved_by uuid, resolution_note text,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_itc_mismatch_status ON itc_mismatch_cases (tenant_id, status);
