-- ============================================================================
-- Anaya Platform — POS microservice
-- Service : pos
-- Module  : POS & Store Ops (D2 module 08)
-- Database: anaya_pos  (database name noted here only; create it separately)
-- Source  : D5 Data Model, R3 Allocate/Sell/Fulfil (ATP, Process T, OFF-01–OFF-10),
--           R4 Settle/Analyze/Learn (anomaly rules A01–A09), M01 freeze (Option B),
--           Phase 1 PlantUML (Detail 2 — Allocate-to-Fulfil)
-- Ginesys: Unknown — to verify
-- Notes   : PostgreSQL 16. DDL only, no seed data. Cross-service references are
--           plain uuid columns with no FK across services (see comments).
-- ============================================================================

CREATE SCHEMA IF NOT EXISTS pos;
SET search_path TO pos;

-- ----------------------------------------------------------------------------
-- Day sessions: one open/close cycle per till per day (Process E, day-end G).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS day_sessions (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    store_id        uuid NOT NULL, -- references master.organisation store, no FK across services
    till_id         uuid NOT NULL, -- references master.tills, no FK across services
    opened_by       uuid NOT NULL, -- JWT actor (Slice 3 S-E2.1), never body-supplied
    business_date   date NOT NULL, -- store timezone/cut-off trading date (S-E5.1), server-set
    closed_by       uuid,
    close_override_reason text, -- force-close reason when guards were overridden (S-E5.2)
    close_approved_by uuid,
    reopen_of_session_id uuid REFERENCES day_sessions (id), -- supervised re-open (S-E5.1)
    reopen_reason   text,
    reopen_approved_by uuid,
    opened_at       timestamptz NOT NULL DEFAULT now(),
    opening_cash    numeric(18,2) NOT NULL,
    status          text NOT NULL CHECK (status IN ('OPEN', 'CLOSED')),
    closed_at       timestamptz,
    closing_cash    numeric(18,2),
    expected_cash   numeric(18,2),
    variance        numeric(18,2),
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE day_sessions IS 'One till day: open with cash, close with counted cash and variance.';

CREATE INDEX IF NOT EXISTS idx_day_sessions_tenant ON day_sessions (tenant_id);
CREATE INDEX IF NOT EXISTS idx_day_sessions_store ON day_sessions (store_id);
CREATE INDEX IF NOT EXISTS idx_day_sessions_till ON day_sessions (till_id);
CREATE INDEX IF NOT EXISTS idx_day_sessions_status ON day_sessions (status);
CREATE INDEX IF NOT EXISTS idx_day_sessions_till_business_date ON day_sessions (till_id, business_date);
-- DB-enforced single OPEN session per till (S-E5.1): the race the handler
-- check alone cannot close.
CREATE UNIQUE INDEX IF NOT EXISTS uq_day_sessions_one_open_per_till
    ON day_sessions (tenant_id, till_id) WHERE status = 'OPEN';

-- ----------------------------------------------------------------------------
-- Sales: one POS invoice. Charged price stands even if the master price
-- changes later (R3 OFF-01–OFF-10, server-wins for masters only).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS sales (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    invoice_number  text NOT NULL UNIQUE,
    store_id        uuid NOT NULL, -- references master.organisation store, no FK across services
    till_id         uuid NOT NULL, -- references master.tills, no FK across services
    day_session_id  uuid REFERENCES day_sessions (id),
    customer_id     uuid, -- references customer.customers, no FK across services
    status          text NOT NULL CHECK (status IN ('DRAFT', 'COMPLETED', 'VOIDED', 'RETURNED')),
    subtotal        numeric(18,2) NOT NULL,
    discount_total  numeric(18,2) NOT NULL DEFAULT 0,
    tax_total       numeric(18,2) NOT NULL,
    grand_total     numeric(18,2) NOT NULL,
    offline_created boolean NOT NULL DEFAULT false,
    synced_at       timestamptz,
    idempotency_key text NOT NULL UNIQUE,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE sales IS 'One POS sale and its invoice; offline sales sync up with an idempotency key.';

CREATE INDEX IF NOT EXISTS idx_sales_tenant ON sales (tenant_id);
CREATE INDEX IF NOT EXISTS idx_sales_store ON sales (store_id);
CREATE INDEX IF NOT EXISTS idx_sales_day_session ON sales (day_session_id);
CREATE INDEX IF NOT EXISTS idx_sales_customer ON sales (customer_id);
CREATE INDEX IF NOT EXISTS idx_sales_status ON sales (status);

-- ----------------------------------------------------------------------------
-- Sale lines: one SKU per line, with batch when the item is batch-tracked.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS sale_lines (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    sale_id     uuid NOT NULL REFERENCES sales (id),
    sku_id      uuid NOT NULL, -- references catalog.skus, no FK across services
    qty         numeric(18,4) NOT NULL,
    qty_returned numeric(18,4) NOT NULL DEFAULT 0
        CHECK (qty_returned >= 0 AND qty_returned <= qty), -- accumulated by the ReturnReceived consumer (2026-12-19); a bill cannot be returned beyond what it sold
    unit_price  numeric(18,2) NOT NULL,
    discount    numeric(18,2) NOT NULL DEFAULT 0,
    tax_rate    numeric(5,2) NOT NULL,
    tax_amount  numeric(18,2) NOT NULL,
    line_total  numeric(18,2) NOT NULL,
    batch_id    uuid, -- references inventory.batches, no FK across services
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE sale_lines IS 'Items sold on one sale, with price, tax and batch where tracked.';

CREATE INDEX IF NOT EXISTS idx_sale_lines_tenant ON sale_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_sale_lines_sale ON sale_lines (sale_id);
CREATE INDEX IF NOT EXISTS idx_sale_lines_sku ON sale_lines (sku_id);

-- ----------------------------------------------------------------------------
-- Sale payments: one row per payment method used on a sale.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS sale_payments (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    sale_id     uuid NOT NULL REFERENCES sales (id),
    method      text NOT NULL CHECK (method IN ('CASH', 'UPI', 'CARD', 'VOUCHER', 'CREDIT')),
    amount      numeric(18,2) NOT NULL,
    reference   text,
    status      text NOT NULL CHECK (status IN ('AUTHORISED', 'CAPTURED', 'FAILED', 'REFUNDED')),
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE sale_payments IS 'How a sale was paid, one row per payment method.';

CREATE INDEX IF NOT EXISTS idx_sale_payments_tenant ON sale_payments (tenant_id);
CREATE INDEX IF NOT EXISTS idx_sale_payments_sale ON sale_payments (sale_id);

-- ----------------------------------------------------------------------------
-- Voids: a voided sale is recorded, never deleted.
-- A02 void/discount abuse: a void needs approval (approved_by).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS voids (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    sale_id     uuid NOT NULL REFERENCES sales (id),
    reason_code text NOT NULL, -- TO CONFIRM: void reason-code set (M01 ORG-12–14)
    voided_by   uuid NOT NULL,
    approved_by uuid NOT NULL,
    voided_at   timestamptz NOT NULL DEFAULT now(),
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE voids IS 'Record of a voided sale, with who voided it and who approved it.';

CREATE INDEX IF NOT EXISTS idx_voids_tenant ON voids (tenant_id);
CREATE INDEX IF NOT EXISTS idx_voids_sale ON voids (sale_id);

-- ----------------------------------------------------------------------------
-- Offline sync queue: documents created offline wait here until the
-- store is back online (R3 OFF-01–OFF-10).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS offline_sync_queue (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    document_type   text NOT NULL,
    document_id     uuid NOT NULL,
    payload         jsonb NOT NULL,
    status          text NOT NULL CHECK (status IN ('QUEUED', 'SYNCED', 'FAILED', 'CONFLICT')),
    attempts        integer NOT NULL DEFAULT 0,
    last_error      text,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE offline_sync_queue IS 'Offline documents waiting to sync up to head office.';

CREATE INDEX IF NOT EXISTS idx_offline_sync_queue_tenant ON offline_sync_queue (tenant_id);
CREATE INDEX IF NOT EXISTS idx_offline_sync_queue_status ON offline_sync_queue (status);
CREATE INDEX IF NOT EXISTS idx_offline_sync_queue_document ON offline_sync_queue (document_type, document_id);

-- ----------------------------------------------------------------------------
-- Sync conflicts: where local and server copies disagree, a person decides.
-- Server wins for masters; the charged price on a bill never changes.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS sync_conflicts (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    document_type   text NOT NULL,
    document_id     uuid NOT NULL,
    local_payload   jsonb,
    server_payload  jsonb,
    status          text NOT NULL CHECK (status IN ('OPEN', 'RESOLVED')),
    resolved_by     uuid,
    resolution      text,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE sync_conflicts IS 'Sync disagreements between till and server, resolved by a person.';

CREATE INDEX IF NOT EXISTS idx_sync_conflicts_tenant ON sync_conflicts (tenant_id);
CREATE INDEX IF NOT EXISTS idx_sync_conflicts_status ON sync_conflicts (status);
CREATE INDEX IF NOT EXISTS idx_sync_conflicts_document ON sync_conflicts (document_type, document_id);

-- ----------------------------------------------------------------------------
-- POS audit log: append-only sensitive-action record (Slice 3 S-E2.2).
-- Day open/re-open/close/override, voids, conflict resolutions; both actors
-- recorded for manager overrides. No update/delete path in the API.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS pos_audit_log (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    store_id    uuid,
    till_id     uuid,
    actor_id    uuid NOT NULL,
    approver_id uuid,
    action      text NOT NULL,
    entity_type text NOT NULL,
    entity_id   uuid NOT NULL,
    reason      text,
    details     text,
    created_at  timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE pos_audit_log IS 'Append-only POS sensitive-action audit (actor + approver).';

CREATE INDEX IF NOT EXISTS idx_pos_audit_log_store_created ON pos_audit_log (store_id, created_at);
CREATE INDEX IF NOT EXISTS idx_pos_audit_log_actor_created ON pos_audit_log (actor_id, created_at);
CREATE INDEX IF NOT EXISTS idx_pos_audit_log_action ON pos_audit_log (action);
CREATE INDEX IF NOT EXISTS idx_pos_audit_log_tenant ON pos_audit_log (tenant_id);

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

-- ----------------------------------------------------------------------------
-- Slice 4 (2026-12-19): device provisioning + master sync (S-E3.1-S-E3.4).
-- Existing databases: run this whole block once (all statements are new
-- tables/indexes; no ALTER of existing tables).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS enrolled_devices (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id           uuid NOT NULL,
    store_id            uuid NOT NULL, -- references identity.stores, no FK across services
    till_id             uuid,          -- references identity.registers (TILL only)
    device_type         text NOT NULL CHECK (device_type IN ('TILL', 'HANDHELD')),
    code                text NOT NULL,
    name                text NOT NULL,
    status              text NOT NULL CHECK (status IN ('PENDING', 'ACTIVE', 'REVOKED')),
    enrolment_code_hash text, -- SHA-256 hash only; code shown once, burned on enrol
    enrolment_expires_at timestamptz,
    credential_hash     text, -- SHA-256 hash only; credential shown once at enrolment
    price_list_id       uuid, -- device override; null inherits store assignment
    capabilities        jsonb,
    peripheral_profile  jsonb,
    app_version         text,
    platform            text,
    last_seen_at        timestamptz,
    acked_pack_version  bigint NOT NULL DEFAULT 0,
    acked_at            timestamptz,
    queue_depth         integer NOT NULL DEFAULT 0,
    oldest_queued_at    timestamptz,
    queued_value        numeric(18,2) NOT NULL DEFAULT 0,
    printer_status      text,
    revoked_at          timestamptz,
    revoke_reason       text,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    created_by          uuid,
    updated_by          uuid,
    version             integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE enrolled_devices IS 'Enrolled till/handheld devices bound to a store (and register for tills); hashes only, never plaintext secrets.';
CREATE UNIQUE INDEX IF NOT EXISTS uq_enrolled_devices_one_live_per_till
    ON enrolled_devices (tenant_id, till_id)
    WHERE till_id IS NOT NULL AND status <> 'REVOKED';
CREATE INDEX IF NOT EXISTS idx_enrolled_devices_store_status ON enrolled_devices (store_id, status);

CREATE TABLE IF NOT EXISTS store_assortments (
    id         uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id  uuid NOT NULL,
    store_id   uuid NOT NULL,
    sku_id     uuid NOT NULL, -- references catalog.skus, no FK across services
    status     text NOT NULL CHECK (status IN ('LISTED', 'DELISTED', 'BLOCKED', 'RECALLED')),
    reason     text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version    integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, store_id, sku_id)
);
COMMENT ON TABLE store_assortments IS 'Per-store SKU listing; BLOCKED/RECALLED is a forced pack update and blocks sale.';
CREATE INDEX IF NOT EXISTS idx_store_assortments_store_status ON store_assortments (store_id, status);

CREATE TABLE IF NOT EXISTS store_price_list_assignments (
    id             uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id      uuid NOT NULL,
    store_id       uuid NOT NULL,
    price_list_id  uuid NOT NULL, -- references pricing.price_lists, no FK across services
    effective_from date,
    created_at     timestamptz NOT NULL DEFAULT now(),
    updated_at     timestamptz NOT NULL DEFAULT now(),
    created_by     uuid,
    updated_by     uuid,
    version        integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, store_id)
);
COMMENT ON TABLE store_price_list_assignments IS 'Which price list a store sells from; devices inherit unless overridden.';

CREATE TABLE IF NOT EXISTS master_pack_items (
    id           uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id    uuid NOT NULL,
    scope_key    text NOT NULL, -- ALL | STORE:{storeId} | PRICELIST:{priceListId}
    entity_type  text NOT NULL, -- SKU/CATEGORY/UOM/TAX_SLAB/PRICE/PROMOTION/ASSORTMENT/...
    entity_id    uuid NOT NULL,
    sku_id       uuid,
    payload      jsonb NOT NULL,
    is_sellable  boolean NOT NULL DEFAULT true,
    is_forced    boolean NOT NULL DEFAULT false,
    pack_version bigint NOT NULL DEFAULT 0,
    created_at   timestamptz NOT NULL DEFAULT now(),
    updated_at   timestamptz NOT NULL DEFAULT now(),
    created_by   uuid,
    updated_by   uuid,
    version      integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, scope_key, entity_type, entity_id)
);
COMMENT ON TABLE master_pack_items IS 'Current master pack projection as tills should hold it; non-sellable rows are tombstones.';
CREATE INDEX IF NOT EXISTS idx_master_pack_items_sku ON master_pack_items (sku_id);

CREATE TABLE IF NOT EXISTS master_changes (
    id             uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id      uuid NOT NULL,
    pack_version   bigint GENERATED ALWAYS AS IDENTITY,
    scope_key      text NOT NULL,
    entity_type    text NOT NULL,
    entity_id      uuid NOT NULL,
    sku_id         uuid,
    operation      text NOT NULL CHECK (operation IN ('UPSERT', 'DELETE', 'BLOCK')),
    payload        jsonb NOT NULL,
    is_forced      boolean NOT NULL DEFAULT false,
    effective_from timestamptz,
    created_at     timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE master_changes IS 'Append-only versioned master change feed; devices delta-pull since their acked version.';
CREATE UNIQUE INDEX IF NOT EXISTS uq_master_changes_pack_version ON master_changes (pack_version);
CREATE INDEX IF NOT EXISTS idx_master_changes_scope_version ON master_changes (tenant_id, scope_key, pack_version);

CREATE TABLE IF NOT EXISTS device_sync_acks (
    id           uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id    uuid NOT NULL,
    device_id    uuid NOT NULL REFERENCES enrolled_devices (id),
    pack_version bigint NOT NULL,
    checksum     text,
    created_at   timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE device_sync_acks IS 'Per-device pack acknowledgement history (till on price book vN acked at T).';
CREATE INDEX IF NOT EXISTS idx_device_sync_acks_device_version ON device_sync_acks (device_id, pack_version);

-- ----------------------------------------------------------------------------
-- Slice 5 (2026-12-19): offline-first POS + ingestion (S-E4.1-S-E4.6).
-- Existing databases: run this whole block once. New table
-- offline_ingestions + nullable columns on sales / sync_conflicts /
-- enrolled_devices. No existing row is rewritten.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS offline_ingestions (
    id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id             uuid NOT NULL,
    device_id             uuid NOT NULL REFERENCES enrolled_devices (id),
    store_id              uuid NOT NULL,
    till_id               uuid,
    document_type         text NOT NULL CHECK (document_type IN
        ('SALE', 'RETURN', 'COUNT', 'RECEIVE_DRAFT', 'PICK_CONFIRM')),
    client_document_id    uuid NOT NULL, -- device IndexedDB localId
    device_sequence       bigint NOT NULL, -- per-device monotonic sequence
    idempotency_key       text NOT NULL,
    invoice_number        text,
    payload_hash          text NOT NULL, -- SHA-256 of canonical payload
    payload               jsonb NOT NULL, -- document exactly as received
    status                text NOT NULL CHECK (status IN ('ACCEPTED', 'REJECTED')),
    reason_code           text,
    reason                text,
    server_sale_id        uuid, -- server identity returned in the ack
    claimed_day_session_id uuid,
    business_date         date, -- server-assigned (S-E4.3)
    client_created_at     timestamptz NOT NULL,
    pack_version_used     bigint,
    cashier_id            uuid,
    grand_total           numeric(18,2) NOT NULL DEFAULT 0,
    conflict_count        integer NOT NULL DEFAULT 0,
    attempts              integer NOT NULL DEFAULT 1,
    first_received_at     timestamptz NOT NULL DEFAULT now(),
    last_received_at      timestamptz NOT NULL DEFAULT now(),
    created_at            timestamptz NOT NULL DEFAULT now(),
    updated_at            timestamptz NOT NULL DEFAULT now(),
    created_by            uuid,
    updated_by            uuid,
    version               integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE offline_ingestions IS 'Server ingestion ledger for offline documents: one row per device document, ack/reject with reasons, duplicate detection by payload hash.';
CREATE UNIQUE INDEX IF NOT EXISTS uq_offline_ingestions_device_document
    ON offline_ingestions (tenant_id, device_id, client_document_id);
CREATE UNIQUE INDEX IF NOT EXISTS uq_offline_ingestions_device_sequence
    ON offline_ingestions (tenant_id, device_id, device_sequence);
CREATE INDEX IF NOT EXISTS idx_offline_ingestions_device_status
    ON offline_ingestions (device_id, status);
CREATE INDEX IF NOT EXISTS idx_offline_ingestions_server_sale
    ON offline_ingestions (server_sale_id);
CREATE INDEX IF NOT EXISTS idx_offline_ingestions_tenant ON offline_ingestions (tenant_id);

ALTER TABLE sales ADD COLUMN IF NOT EXISTS device_id uuid;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS client_document_id uuid;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS device_sequence bigint;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS business_date date;
COMMENT ON COLUMN sales.business_date IS 'Server-assigned business date for ingested offline sales; null for online sales (session carries the date).';

ALTER TABLE sync_conflicts ADD COLUMN IF NOT EXISTS conflict_type text NOT NULL DEFAULT 'MANUAL';
ALTER TABLE sync_conflicts ADD COLUMN IF NOT EXISTS device_id uuid;
ALTER TABLE sync_conflicts ADD COLUMN IF NOT EXISTS ingestion_id uuid;
ALTER TABLE sync_conflicts ADD COLUMN IF NOT EXISTS detail text;
ALTER TABLE sync_conflicts ADD COLUMN IF NOT EXISTS executed_action text;
ALTER TABLE sync_conflicts ADD COLUMN IF NOT EXISTS executed_at timestamptz;
CREATE INDEX IF NOT EXISTS idx_sync_conflicts_device_status
    ON sync_conflicts (device_id, status);

ALTER TABLE enrolled_devices ADD COLUMN IF NOT EXISTS last_ingested_sequence bigint NOT NULL DEFAULT 0;
ALTER TABLE enrolled_devices ADD COLUMN IF NOT EXISTS last_ingested_at timestamptz;

-- ============================================================================
-- Slice 6 — POS money authority + lifecycle/cash (2026-12-19)
-- Run once on an existing POS database. Fresh installs run the whole file.
-- ============================================================================

-- Sale lifecycle: HELD status, cashier/shift/training, hold/recall,
-- server invoice series, receipt print count (S-E5.3/4/9/11, S-E2.7).
ALTER TABLE sales DROP CONSTRAINT IF EXISTS sales_status_check;
ALTER TABLE sales ADD CONSTRAINT sales_status_check
    CHECK (status IN ('DRAFT', 'HELD', 'COMPLETED', 'VOIDED', 'RETURNED'));
ALTER TABLE sales ADD COLUMN IF NOT EXISTS cashier_id uuid;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS shift_id uuid;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS is_training boolean NOT NULL DEFAULT false;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS hold_reason text;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS recall_code text;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS held_at timestamptz;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS held_by uuid;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS hold_expires_at timestamptz;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS invoice_series text;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS invoice_serial bigint;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS receipt_print_count integer NOT NULL DEFAULT 0;
-- Invoice uniqueness scoped tenant+store+series (S-E2.7): two stores may
-- bill the same serial in their own series.
ALTER TABLE sales DROP CONSTRAINT IF EXISTS sales_invoice_number_key;
CREATE UNIQUE INDEX IF NOT EXISTS uq_sales_tenant_store_invoice
    ON sales (tenant_id, store_id, invoice_number);
CREATE UNIQUE INDEX IF NOT EXISTS uq_sales_invoice_serial
    ON sales (tenant_id, store_id, invoice_series, invoice_serial)
    WHERE invoice_serial IS NOT NULL;
CREATE INDEX IF NOT EXISTS idx_sales_held ON sales (store_id, status) WHERE status = 'HELD';
CREATE INDEX IF NOT EXISTS idx_sales_shift ON sales (shift_id);

-- Line money-authority snapshot (S-E2.3 price, S-E2.4 tax split,
-- S-E2.5 discount reason, S-E2.6 promotion, S-E2.14 UoM/serial/expiry).
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS hsn_code text;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS taxable_value numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS cgst_amount numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS sgst_amount numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS igst_amount numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS cess_amount numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS cess_rate numeric(5,2) NOT NULL DEFAULT 0;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS tax_inclusive boolean NOT NULL DEFAULT false;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS price_source text NOT NULL DEFAULT 'CLIENT';
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS price_list_id uuid;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS pack_version bigint;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS client_unit_price numeric(18,2);
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS discount_reason_code text;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS promotion_code text;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS sell_uom_id uuid;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS pack_multiplier numeric(18,4) NOT NULL DEFAULT 1;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS serial_number text;
ALTER TABLE sale_lines ADD COLUMN IF NOT EXISTS expiry_date date;

-- Tender rules (S-E2.8/S-E2.9): credit due date, authorisation time,
-- electronic reference spends once.
ALTER TABLE sale_payments ADD COLUMN IF NOT EXISTS due_date date;
ALTER TABLE sale_payments ADD COLUMN IF NOT EXISTS authorised_at timestamptz;
CREATE UNIQUE INDEX IF NOT EXISTS uq_sale_payments_tender_reference
    ON sale_payments (tenant_id, method, reference)
    WHERE reference IS NOT NULL AND method <> 'CASH' AND status <> 'FAILED';

-- Blind close (S-E5.6/S-E5.7).
ALTER TABLE day_sessions ADD COLUMN IF NOT EXISTS denomination_count jsonb;
ALTER TABLE day_sessions ADD COLUMN IF NOT EXISTS variance_reason text;
ALTER TABLE day_sessions ADD COLUMN IF NOT EXISTS variance_approved_by uuid;
ALTER TABLE day_sessions ADD COLUMN IF NOT EXISTS z_number bigint;
ALTER TABLE day_sessions ADD COLUMN IF NOT EXISTS z_print_count integer NOT NULL DEFAULT 0;

-- Cashier shifts inside the day (S-E5.3).
CREATE TABLE IF NOT EXISTS shift_sessions (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    day_session_id  uuid NOT NULL REFERENCES day_sessions (id),
    store_id        uuid NOT NULL,
    till_id         uuid NOT NULL,
    cashier_id      uuid NOT NULL, -- JWT actor, never body-supplied
    status          text NOT NULL CHECK (status IN ('OPEN', 'CLOSED')),
    opened_at       timestamptz NOT NULL DEFAULT now(),
    opening_float   numeric(18,2) NOT NULL DEFAULT 0,
    closed_at       timestamptz,
    closed_by       uuid,
    handover_count  numeric(18,2), -- blind handover count
    handover_note   text,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE shift_sessions IS 'Cashier shift inside a day session: sign-on/off, float, blind handover.';
CREATE UNIQUE INDEX IF NOT EXISTS uq_shift_sessions_one_open_per_till
    ON shift_sessions (tenant_id, till_id) WHERE status = 'OPEN';
CREATE INDEX IF NOT EXISTS idx_shift_sessions_day_cashier
    ON shift_sessions (day_session_id, cashier_id);

-- Drawer ledger (S-E5.5): every legitimate cash movement, signed.
CREATE TABLE IF NOT EXISTS cash_movements (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    day_session_id  uuid NOT NULL REFERENCES day_sessions (id),
    store_id        uuid NOT NULL,
    till_id         uuid NOT NULL,
    shift_id        uuid,
    movement_type   text NOT NULL CHECK (movement_type IN
        ('PAID_IN','PAID_OUT','PETTY','SUPPLIER_PAYMENT','DROP','PICKUP',
         'SAFE_DROP','REFUND_CASH','VOID_CASH_BACK','EXCHANGE_DIFFERENCE')),
    amount          numeric(18,2) NOT NULL CHECK (amount > 0),
    signed_amount   numeric(18,2) NOT NULL, -- + into drawer, - out
    reason          text NOT NULL,
    reference       text,
    recorded_by     uuid NOT NULL,
    approved_by     uuid,
    denomination_count jsonb,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE cash_movements IS 'Drawer cash ledger: paid-in/out, petty, supplier, drop/pickup/safe, cash refunds, void cash-back. Expected cash includes these.';
CREATE INDEX IF NOT EXISTS idx_cash_movements_session_type
    ON cash_movements (day_session_id, movement_type);

-- Immutable Z snapshot (S-E5.7).
CREATE TABLE IF NOT EXISTS day_close_reports (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    day_session_id  uuid NOT NULL UNIQUE REFERENCES day_sessions (id),
    store_id        uuid NOT NULL,
    till_id         uuid NOT NULL,
    business_date   date NOT NULL,
    z_number        bigint NOT NULL,
    snapshot        jsonb NOT NULL, -- tender/tax/cashier/void/discount/refund breakdown, frozen at close
    expected_cash   numeric(18,2) NOT NULL,
    closing_cash    numeric(18,2) NOT NULL,
    variance        numeric(18,2) NOT NULL,
    closed_by       uuid NOT NULL,
    print_count     integer NOT NULL DEFAULT 0,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE day_close_reports IS 'Sequential Z report frozen at day close; late sync/void cannot drift it.';
CREATE UNIQUE INDEX IF NOT EXISTS uq_day_close_reports_z
    ON day_close_reports (tenant_id, till_id, z_number);

-- Server invoice series counters (S-E2.7).
CREATE TABLE IF NOT EXISTS invoice_series (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    store_id        uuid NOT NULL,
    financial_year  text NOT NULL, -- Indian FY Apr-Mar, e.g. 2026-27
    series_code     text NOT NULL DEFAULT 'INV',
    next_serial     bigint NOT NULL DEFAULT 1,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE invoice_series IS 'Invoice serial counter per store+FY+series; allocated at completion, blocks reservable for offline tills.';
CREATE UNIQUE INDEX IF NOT EXISTS uq_invoice_series_store_fy
    ON invoice_series (tenant_id, store_id, financial_year, series_code);

-- Retained line-void evidence (S-E2.10).
CREATE TABLE IF NOT EXISTS sale_line_voids (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    sale_id         uuid NOT NULL REFERENCES sales (id),
    sale_line_id    uuid NOT NULL,
    sku_id          uuid NOT NULL,
    qty             numeric(18,4) NOT NULL,
    unit_price      numeric(18,2) NOT NULL,
    line_total      numeric(18,2) NOT NULL,
    reason          text NOT NULL,
    voided_by       uuid NOT NULL,
    approved_by     uuid,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE sale_line_voids IS 'Removed draft lines retained as evidence (item/qty/value/reason/actor).';
CREATE INDEX IF NOT EXISTS idx_sale_line_voids_sale ON sale_line_voids (sale_id);

-- Slice 7 (S-E6.7/S-E6.8/S-E6.9): handheld task inbox + label print
-- queue; SCAN_DEDUCT offline document type. Existing DBs: run once.
CREATE TABLE IF NOT EXISTS handheld_tasks (
    id             uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id      uuid NOT NULL,
    store_id       uuid NOT NULL,
    device_id      uuid,
    operator_id    uuid,
    task_type      text NOT NULL CHECK (task_type IN ('RECEIVE','COUNT','PICK','DISPATCH','PRICE_CHECK','LABEL')),
    title          text NOT NULL,
    reference      text,
    status         text NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN','CLAIMED','COMPLETED','CANCELLED')),
    expected_lines integer NOT NULL DEFAULT 0,
    scanned_lines  integer NOT NULL DEFAULT 0,
    scanned_qty    numeric(18,4) NOT NULL DEFAULT 0,
    note           text,
    claimed_at     timestamptz,
    completed_at   timestamptz,
    created_at     timestamptz NOT NULL DEFAULT now(),
    updated_at     timestamptz NOT NULL DEFAULT now(),
    created_by     uuid,
    updated_by     uuid,
    version        integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE handheld_tasks IS 'Handheld work assignments per enrolled device/operator (receive/count/pick/dispatch/price-check/label).';
CREATE INDEX IF NOT EXISTS idx_handheld_tasks_store_status ON handheld_tasks (store_id, status);
CREATE INDEX IF NOT EXISTS idx_handheld_tasks_device ON handheld_tasks (device_id);
CREATE INDEX IF NOT EXISTS idx_handheld_tasks_operator ON handheld_tasks (operator_id);

CREATE TABLE IF NOT EXISTS label_print_jobs (
    id               uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id        uuid NOT NULL,
    store_id         uuid NOT NULL,
    device_id        uuid,
    template         text NOT NULL CHECK (template IN ('SHELF_EDGE','BATCH','GRN','CARTON','SHIPPING')),
    payload          jsonb NOT NULL DEFAULT '{}'::jsonb,
    rendered_payload text,
    copies           integer NOT NULL DEFAULT 1 CHECK (copies BETWEEN 1 AND 100),
    status           text NOT NULL DEFAULT 'QUEUED' CHECK (status IN ('QUEUED','PRINTED','FAILED')),
    failure_reason   text,
    reprint_of_job_id uuid,
    requested_by     uuid,
    printed_at       timestamptz,
    created_at       timestamptz NOT NULL DEFAULT now(),
    updated_at       timestamptz NOT NULL DEFAULT now(),
    created_by       uuid,
    updated_by       uuid,
    version          integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE label_print_jobs IS 'Queued label prints with payload; PRINTED only on confirmation, reprint is a linked job. Printer is a placeholder abstraction.';
CREATE INDEX IF NOT EXISTS idx_label_print_jobs_store_status ON label_print_jobs (store_id, status);
CREATE INDEX IF NOT EXISTS idx_label_print_jobs_reprint ON label_print_jobs (reprint_of_job_id);

-- SCAN_DEDUCT joins the offline document types (check constraint swap).
ALTER TABLE offline_ingestions DROP CONSTRAINT IF EXISTS offline_ingestions_document_type_check;
ALTER TABLE offline_ingestions ADD CONSTRAINT offline_ingestions_document_type_check
    CHECK (document_type IN ('SALE','RETURN','COUNT','RECEIVE_DRAFT','PICK_CONFIRM','SCAN_DEDUCT'));

-- Slice 10 Part B (S-E13.5 till customer linking): customer phone snapshot
-- + attach timestamp on sales; POINTS/COUPON till tenders. Existing DBs:
-- run once. Permission pos.customer.attach is seeded by Identity
-- (catalog 81) — re-seed + re-login.
ALTER TABLE sales ADD COLUMN IF NOT EXISTS customer_phone text;
ALTER TABLE sales ADD COLUMN IF NOT EXISTS customer_attached_at timestamptz;
COMMENT ON COLUMN sales.customer_phone IS 'Normalised phone snapshot at customer attach (D-3 phone-first identity); null = walk-in.';
ALTER TABLE sale_payments DROP CONSTRAINT IF EXISTS sale_payments_method_check;
ALTER TABLE sale_payments DROP CONSTRAINT IF EXISTS "CK_SalePayments_Method";
ALTER TABLE sale_payments ADD CONSTRAINT sale_payments_method_check
    CHECK (method IN ('CASH','UPI','CARD','VOUCHER','CREDIT','POINTS','COUPON'));

-- Slice A (2026-12-26) append: GIFT_CARD tender. Existing DBs: run once.
ALTER TABLE sale_payments DROP CONSTRAINT IF EXISTS sale_payments_method_check;
ALTER TABLE sale_payments DROP CONSTRAINT IF EXISTS "CK_SalePayments_Method";
ALTER TABLE sale_payments ADD CONSTRAINT sale_payments_method_check
    CHECK (method IN ('CASH','UPI','CARD','VOUCHER','CREDIT','POINTS','COUPON','GIFT_CARD'));
-- Gift cards are multi-use until balance exhausted (Finance redeem is the
-- atomic balance guard), so the single-use tender-reference index exempts them.
DROP INDEX IF EXISTS uq_sale_payments_tender_reference;
CREATE UNIQUE INDEX IF NOT EXISTS uq_sale_payments_tender_reference
    ON sale_payments (tenant_id, method, reference)
    WHERE reference IS NOT NULL AND method NOT IN ('CASH','GIFT_CARD') AND status <> 'FAILED';
