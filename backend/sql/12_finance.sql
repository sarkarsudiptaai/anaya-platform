-- ============================================================================
-- Service: Finance
-- Module: Finance & Accounting (Module 12 / D9 Phase 6)
-- Database: anaya_finance
-- Source docs: D5 Data Model (financial ledger: money only, no stock
--   quantities), D8 Reporting & KPI Catalog, R4 Settle/Analyze/Learn
--   (Finance & Reconciliation F01-F10), D9 Roadmap (RQ-24-RQ-27).
-- Ginesys: Unknown — to verify.
-- Conventions: snake_case, plural table names; PK id uuid DEFAULT
--   gen_random_uuid(); money numeric(18,2); quantities numeric(18,4);
--   rates numeric(5,2); timestamps timestamptz. Foreign keys only within
--   this file. Cross-service references are plain uuid columns.
-- ============================================================================

CREATE SCHEMA IF NOT EXISTS finance;
SET search_path TO finance;

-- ---------------------------------------------------------------------------
-- gl_accounts: chart of accounts (money only; no stock quantities).
-- D-4: built-in GL vs external accounting deferred to Phase 6 entry.
-- This file defines the structure only; the decision is not made here.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS gl_accounts (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    code text NOT NULL,
    name text NOT NULL,
    account_type text NOT NULL CHECK (account_type IN ('ASSET', 'LIABILITY', 'EQUITY', 'REVENUE', 'EXPENSE')),
    parent_id uuid REFERENCES gl_accounts (id),
    status text NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'INACTIVE')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE gl_accounts IS 'Chart of accounts; money only, no stock quantities.';

CREATE INDEX IF NOT EXISTS idx_gl_accounts_tenant_id ON gl_accounts (tenant_id);
CREATE INDEX IF NOT EXISTS idx_gl_accounts_parent_id ON gl_accounts (parent_id);

-- ---------------------------------------------------------------------------
-- journal_entries: header of a journal entry (double-entry posting).
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS journal_entries (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    entry_number text NOT NULL,
    entry_date date NOT NULL,
    source_type text NOT NULL,
    source_id uuid NOT NULL,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'POSTED', 'REVERSED')),
    narration text,
    idempotency_key text UNIQUE,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, entry_number)
);
COMMENT ON TABLE journal_entries IS 'Journal entry header; one entry per posted document.';

CREATE INDEX IF NOT EXISTS idx_journal_entries_tenant_id ON journal_entries (tenant_id);
CREATE INDEX IF NOT EXISTS idx_journal_entries_source_id ON journal_entries (source_id);

-- ---------------------------------------------------------------------------
-- journal_lines: debit/credit lines of a journal entry.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS journal_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    journal_entry_id uuid NOT NULL REFERENCES journal_entries (id),
    gl_account_id uuid NOT NULL REFERENCES gl_accounts (id),
    debit numeric(18,2) NOT NULL DEFAULT 0,
    credit numeric(18,2) NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    CHECK (debit = 0 OR credit = 0)
);
COMMENT ON TABLE journal_lines IS 'Debit or credit line of a journal entry; a line is never both.';

CREATE INDEX IF NOT EXISTS idx_journal_lines_tenant_id ON journal_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_journal_lines_journal_entry_id ON journal_lines (journal_entry_id);
CREATE INDEX IF NOT EXISTS idx_journal_lines_gl_account_id ON journal_lines (gl_account_id);

-- ---------------------------------------------------------------------------
-- payables: amounts owed to suppliers (supplier_id / invoice_id live in
-- the procurement service; no FK across services).
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS payables (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    supplier_id uuid NOT NULL, -- references procurement.suppliers, no FK across services
    invoice_id uuid NOT NULL, -- references procurement.supplier_invoices, no FK across services
    amount numeric(18,2) NOT NULL,
    due_date date NOT NULL,
    status text NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN', 'PARTIAL', 'PAID', 'OVERDUE')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE payables IS 'Amounts owed to suppliers, with due date and payment status.';

CREATE INDEX IF NOT EXISTS idx_payables_tenant_id ON payables (tenant_id);
CREATE INDEX IF NOT EXISTS idx_payables_supplier_id ON payables (supplier_id);
CREATE INDEX IF NOT EXISTS idx_payables_invoice_id ON payables (invoice_id);

-- ---------------------------------------------------------------------------
-- receivables: amounts owed by B2B customers (customer / order live in
-- the sales service; no FK across services).
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS receivables (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    b2b_customer_id uuid, -- references sales.b2b_customers, no FK across services
    order_id uuid, -- references sales.b2b_orders, no FK across services
    amount numeric(18,2) NOT NULL,
    due_date date NOT NULL,
    status text NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN', 'PARTIAL', 'PAID', 'OVERDUE')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE receivables IS 'Amounts owed by B2B customers, with due date and payment status.';

CREATE INDEX IF NOT EXISTS idx_receivables_tenant_id ON receivables (tenant_id);
CREATE INDEX IF NOT EXISTS idx_receivables_b2b_customer_id ON receivables (b2b_customer_id);
CREATE INDEX IF NOT EXISTS idx_receivables_order_id ON receivables (order_id);

-- ---------------------------------------------------------------------------
-- payments: a payment against one payable or one receivable.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS payments (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    payable_id uuid REFERENCES payables (id),
    receivable_id uuid REFERENCES receivables (id),
    amount numeric(18,2) NOT NULL,
    method text NOT NULL CHECK (method IN ('CASH', 'BANK', 'UPI', 'CARD')),
    paid_at timestamptz NOT NULL,
    reference text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    CHECK (payable_id IS NOT NULL OR receivable_id IS NOT NULL)
);
COMMENT ON TABLE payments IS 'A payment against one payable or one receivable.';

CREATE INDEX IF NOT EXISTS idx_payments_tenant_id ON payments (tenant_id);
CREATE INDEX IF NOT EXISTS idx_payments_payable_id ON payments (payable_id);
CREATE INDEX IF NOT EXISTS idx_payments_receivable_id ON payments (receivable_id);

-- ---------------------------------------------------------------------------
-- settlements: day-end / payment settlement runs.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS settlements (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    settlement_date date NOT NULL,
    method text NOT NULL,
    amount numeric(18,2) NOT NULL,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'COMPLETED', 'FAILED')),
    reconciled boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE settlements IS 'Day-end or payment settlement runs and their outcome.';

CREATE INDEX IF NOT EXISTS idx_settlements_tenant_id ON settlements (tenant_id);

-- ---------------------------------------------------------------------------
-- bank_accounts: bank accounts used for settlement and reconciliation.
-- -- TO CONFIRM: bank names, account numbers and IFSC values come from the
--    master-data freeze; nothing is seeded here.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS bank_accounts (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    bank_name text NOT NULL,
    account_number_masked text NOT NULL,
    ifsc text,
    status text NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'INACTIVE')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE bank_accounts IS 'Bank accounts used for settlement and reconciliation.';

CREATE INDEX IF NOT EXISTS idx_bank_accounts_tenant_id ON bank_accounts (tenant_id);

-- ---------------------------------------------------------------------------
-- budgets: approved or draft budgets per fiscal year and module.
-- -- TO CONFIRM: fiscal year naming and module list come from the
--    master-data freeze; nothing is seeded here.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS budgets (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    fiscal_year text NOT NULL,
    module text NOT NULL,
    amount numeric(18,2) NOT NULL,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'APPROVED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE budgets IS 'Budgets per fiscal year and module.';

CREATE INDEX IF NOT EXISTS idx_budgets_tenant_id ON budgets (tenant_id);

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
-- Slice 12 (E10) — SIMPLE TRADITIONAL finance, not accounting software.
-- D-4 FREEZE (Babi, 2026-12-20): built-in GL in Anaya Finance is the book of
-- record. Scope (Babi verbatim): "Rio, I want to keep it simple finance
-- module, traditional we are not building accounting here." + "We will keep
-- integration point for accounting data for importing and exporting".
-- Idempotent block: run once on existing DBs.
-- ============================================================================
SET search_path TO finance;

ALTER TABLE journal_entries ADD COLUMN IF NOT EXISTS reversal_of_id uuid;
ALTER TABLE receivables ADD COLUMN IF NOT EXISTS kind text NOT NULL DEFAULT 'B2B';
ALTER TABLE receivables ADD COLUMN IF NOT EXISTS customer_id uuid;
ALTER TABLE payments ADD COLUMN IF NOT EXISTS tds_amount numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE settlements ADD COLUMN IF NOT EXISTS source_type text;
ALTER TABLE settlements ADD COLUMN IF NOT EXISTS source_id uuid;
ALTER TABLE settlements ADD COLUMN IF NOT EXISTS reference text;
ALTER TABLE settlements ADD COLUMN IF NOT EXISTS expected_amount numeric(18,2);
ALTER TABLE budgets ADD COLUMN IF NOT EXISTS check_mode text NOT NULL DEFAULT 'WARN';
CREATE INDEX IF NOT EXISTS idx_settlements_source ON settlements (tenant_id, source_type, source_id);
CREATE UNIQUE INDEX IF NOT EXISTS uq_payables_tenant_invoice ON payables (tenant_id, invoice_id);

CREATE TABLE IF NOT EXISTS finance_periods (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, period text NOT NULL,
    status text NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN','CLOSED','LOCKED')),
    closed_by uuid, closed_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, period));
CREATE TABLE IF NOT EXISTS expenses (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, category text NOT NULL, amount numeric(18,2) NOT NULL,
    method text NOT NULL, expense_date date NOT NULL, store_id uuid,
    note text, reference text,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_expenses_tenant_date ON expenses (tenant_id, expense_date);
CREATE TABLE IF NOT EXISTS gift_cards (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, code text NOT NULL,
    issued_amount numeric(18,2) NOT NULL, balance numeric(18,2) NOT NULL,
    status text NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE','EXHAUSTED','EXPIRED','CANCELLED')),
    expires_on date, customer_id uuid,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code));
CREATE TABLE IF NOT EXISTS gift_card_transactions (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, gift_card_id uuid NOT NULL REFERENCES gift_cards (id),
    kind text NOT NULL, amount numeric(18,2) NOT NULL, balance_after numeric(18,2) NOT NULL,
    sale_id uuid, reference text,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_gift_card_tx_card ON gift_card_transactions (gift_card_id);
CREATE TABLE IF NOT EXISTS bank_statement_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, bank_account_id uuid, statement_date date NOT NULL,
    amount numeric(18,2) NOT NULL, reference text, narration text,
    status text NOT NULL DEFAULT 'UNMATCHED' CHECK (status IN ('UNMATCHED','MATCHED','IGNORED')),
    matched_settlement_id uuid, matched_payment_id uuid, match_note text, import_key text,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE UNIQUE INDEX IF NOT EXISTS uq_statement_import_key
    ON bank_statement_lines (tenant_id, import_key) WHERE import_key IS NOT NULL;
CREATE TABLE IF NOT EXISTS payment_proposals (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, payable_id uuid NOT NULL REFERENCES payables (id),
    gross_amount numeric(18,2) NOT NULL, tds_amount numeric(18,2) NOT NULL DEFAULT 0,
    method text NOT NULL DEFAULT 'BANK',
    status text NOT NULL DEFAULT 'PROPOSED' CHECK (status IN ('PROPOSED','APPROVED','REJECTED','EXECUTED')),
    proposed_by uuid NOT NULL, decided_by uuid, decision_note text, payment_id uuid,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE TABLE IF NOT EXISTS dunning_records (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, receivable_id uuid NOT NULL, channel text NOT NULL DEFAULT 'MANUAL',
    note text NOT NULL, amount_due numeric(18,2) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE TABLE IF NOT EXISTS posting_failures (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, source_type text NOT NULL, source_id uuid NOT NULL,
    reason text NOT NULL, payload_json jsonb,
    status text NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN','RESOLVED','IGNORED')),
    retry_count integer NOT NULL DEFAULT 0, resolved_by uuid, resolution_note text,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_posting_failures_status ON posting_failures (tenant_id, status);
CREATE TABLE IF NOT EXISTS account_mappings (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, anaya_code text NOT NULL, external_code text NOT NULL,
    external_name text,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, anaya_code));
CREATE TABLE IF NOT EXISTS accounting_import_logs (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, import_type text NOT NULL, idempotency_key text NOT NULL,
    rows_received integer NOT NULL, rows_accepted integer NOT NULL,
    rows_rejected integer NOT NULL, detail_json jsonb,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, idempotency_key));
CREATE TABLE IF NOT EXISTS loyalty_liability_snapshots (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, outstanding_points bigint NOT NULL,
    point_value_rupees numeric(18,4) NOT NULL, liability_rupees numeric(18,2) NOT NULL,
    as_of timestamptz NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
