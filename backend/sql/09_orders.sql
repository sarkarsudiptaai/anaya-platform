-- ============================================================================
-- Anaya Platform — Orders microservice
-- Service : orders
-- Module  : Orders & Omnichannel (D2 module 09) — Retail, B2B and OMS channels
-- Database: anaya_orders  (database name noted here only; create it separately)
-- Source  : D5 Data Model, R3 Allocate/Sell/Fulfil (ATP-01–ATP-16, Process T,
--           order states O-1–O-10), M01 freeze (Option B),
--           Phase 1 PlantUML (Detail 2 — Allocate-to-Fulfil)
-- Ginesys: Unknown — to verify
-- Notes   : PostgreSQL 16. DDL only, no seed data. Cross-service references are
--           plain uuid columns with no FK across services (see comments).
-- ============================================================================

CREATE SCHEMA IF NOT EXISTS orders;
SET search_path TO orders;

-- ----------------------------------------------------------------------------
-- Channels: the sales channels an order can come through.
-- Structure only — no seed rows (channel codes to be confirmed at setup).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS channels (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    code        text NOT NULL UNIQUE,
    name        text NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE channels IS 'Sales channels: retail, wholesale, online orders and marketplaces.';

CREATE INDEX IF NOT EXISTS idx_channels_tenant ON channels (tenant_id);

-- ----------------------------------------------------------------------------
-- B2B customers: wholesale and franchise buyers, with a credit limit.
-- -- TO CONFIRM: payment terms and credit limits per buyer (M01 SUP rows).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS b2b_customers (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    code            text NOT NULL,
    legal_name      text NOT NULL,
    gstin           text, -- TO CONFIRM: GSTIN per B2B buyer at onboarding
    credit_limit    numeric(18,2) NOT NULL,
    credit_used     numeric(18,2) NOT NULL DEFAULT 0,
    payment_terms   text, -- TO CONFIRM: payment terms per buyer (agreement terms)
    status          text NOT NULL CHECK (status IN ('ACTIVE', 'BLOCKED', 'INACTIVE')),
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE b2b_customers IS 'Wholesale and franchise buyers, with credit limit and terms.';

CREATE INDEX IF NOT EXISTS idx_b2b_customers_tenant ON b2b_customers (tenant_id);
CREATE INDEX IF NOT EXISTS idx_b2b_customers_status ON b2b_customers (status);

-- ----------------------------------------------------------------------------
-- Orders: one customer order across any channel (states O-1–O-10).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS orders (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    order_number    text NOT NULL UNIQUE,
    channel_id      uuid NOT NULL REFERENCES channels (id),
    b2b_customer_id uuid REFERENCES b2b_customers (id),
    customer_id     uuid, -- references customer.customers, no FK across services
    store_id        uuid, -- references master.organisation store, no FK across services
    status          text NOT NULL CHECK (status IN ('DRAFT', 'CONFIRMED', 'ALLOCATED', 'PICKED', 'PACKED', 'DISPATCHED', 'DELIVERED', 'CLOSED', 'CANCELLED')),
    order_date      date NOT NULL,
    total_amount    numeric(18,2) NOT NULL,
    idempotency_key text NOT NULL UNIQUE,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE orders IS 'One customer order, from draft through delivery and closure.';

CREATE INDEX IF NOT EXISTS idx_orders_tenant ON orders (tenant_id);
CREATE INDEX IF NOT EXISTS idx_orders_channel ON orders (channel_id);
CREATE INDEX IF NOT EXISTS idx_orders_b2b_customer ON orders (b2b_customer_id);
CREATE INDEX IF NOT EXISTS idx_orders_customer ON orders (customer_id);
CREATE INDEX IF NOT EXISTS idx_orders_status ON orders (status);

-- ----------------------------------------------------------------------------
-- Order lines: one SKU per line, with allocated and fulfilled quantities
-- tracked separately so a partial fulfilment stays visible.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS order_lines (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    order_id        uuid NOT NULL REFERENCES orders (id),
    sku_id          uuid NOT NULL, -- references catalog.skus, no FK across services
    qty_ordered     numeric(18,4) NOT NULL,
    qty_allocated   numeric(18,4) NOT NULL DEFAULT 0,
    qty_fulfilled   numeric(18,4) NOT NULL DEFAULT 0,
    unit_price      numeric(18,2) NOT NULL,
    line_total      numeric(18,2) NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE order_lines IS 'Items on one order, with ordered, allocated and fulfilled quantities.';

CREATE INDEX IF NOT EXISTS idx_order_lines_tenant ON order_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_order_lines_order ON order_lines (order_id);
CREATE INDEX IF NOT EXISTS idx_order_lines_sku ON order_lines (sku_id);

-- ----------------------------------------------------------------------------
-- Credit checks: the B2B credit gate (ATP-13) runs before any stock is
-- reserved for a wholesale order. A BLOCKED result holds the order.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS credit_checks (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    b2b_customer_id uuid NOT NULL REFERENCES b2b_customers (id),
    order_id        uuid NOT NULL REFERENCES orders (id),
    requested_amount numeric(18,2) NOT NULL,
    result          text NOT NULL CHECK (result IN ('APPROVED', 'BLOCKED')),
    checked_at      timestamptz NOT NULL DEFAULT now(),
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE credit_checks IS 'B2B credit check result for an order, before stock is reserved.';

CREATE INDEX IF NOT EXISTS idx_credit_checks_tenant ON credit_checks (tenant_id);
CREATE INDEX IF NOT EXISTS idx_credit_checks_b2b_customer ON credit_checks (b2b_customer_id);
CREATE INDEX IF NOT EXISTS idx_credit_checks_order ON credit_checks (order_id);

-- ----------------------------------------------------------------------------
-- Fulfilments: picking, packing and dispatch of an order (Process T).
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS fulfilments (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    order_id        uuid NOT NULL REFERENCES orders (id),
    warehouse_id    uuid, -- references warehouse.warehouses, no FK across services
    status          text NOT NULL CHECK (status IN ('DRAFT', 'PICKED', 'PACKED', 'DISPATCHED', 'DELIVERED', 'CANCELLED')),
    shipped_at       timestamptz,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE fulfilments IS 'Picking, packing and dispatch of one order.';

CREATE INDEX IF NOT EXISTS idx_fulfilments_tenant ON fulfilments (tenant_id);
CREATE INDEX IF NOT EXISTS idx_fulfilments_order ON fulfilments (order_id);
CREATE INDEX IF NOT EXISTS idx_fulfilments_status ON fulfilments (status);

-- ----------------------------------------------------------------------------
-- Fulfilment lines: which order lines, and how much of each, a fulfilment
-- covers. Junction table: id, FKs, tenant and created date only.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS fulfilment_lines (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    fulfilment_id   uuid NOT NULL REFERENCES fulfilments (id),
    order_line_id   uuid NOT NULL REFERENCES order_lines (id),
    qty             numeric(18,4) NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE fulfilment_lines IS 'Which order lines a fulfilment covers, and how much of each.';

CREATE INDEX IF NOT EXISTS idx_fulfilment_lines_tenant ON fulfilment_lines (tenant_id);
CREATE INDEX IF NOT EXISTS idx_fulfilment_lines_fulfilment ON fulfilment_lines (fulfilment_id);
CREATE INDEX IF NOT EXISTS idx_fulfilment_lines_order_line ON fulfilment_lines (order_line_id);

-- ----------------------------------------------------------------------------
-- Deliveries: courier handover and delivery tracking for a fulfilment.
-- ----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS deliveries (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    fulfilment_id   uuid NOT NULL REFERENCES fulfilments (id),
    courier         text NOT NULL,
    tracking_number text,
    status          text NOT NULL CHECK (status IN ('CREATED', 'IN_TRANSIT', 'DELIVERED', 'FAILED')),
    delivered_at    timestamptz,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE deliveries IS 'Courier delivery for a fulfilment, with tracking and delivery time.';

CREATE INDEX IF NOT EXISTS idx_deliveries_tenant ON deliveries (tenant_id);
CREATE INDEX IF NOT EXISTS idx_deliveries_fulfilment ON deliveries (fulfilment_id);
CREATE INDEX IF NOT EXISTS idx_deliveries_status ON deliveries (status);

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

-- ============================================================================
-- Slice 9 — billing + delivery + POD + settlement (E7, 2026-12-20)
-- Existing DBs: run this whole block once (all statements are idempotent:
-- ADD COLUMN IF NOT EXISTS / CREATE TABLE IF NOT EXISTS / constraint swap).
-- Fresh DBs: runs after the base schema above in the same file.
-- ============================================================================

-- Orders: home-delivery / billing fields (S-E7.1/S-E7.10).
ALTER TABLE orders ADD COLUMN IF NOT EXISTS fulfilment_type text NOT NULL DEFAULT 'STANDARD';
ALTER TABLE orders ADD COLUMN IF NOT EXISTS payment_mode text NOT NULL DEFAULT 'PREPAID';
ALTER TABLE orders ADD COLUMN IF NOT EXISTS source_type text;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS delivery_name text;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS delivery_phone text;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS delivery_address text;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS delivery_city text;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS delivery_pincode text;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS delivery_latitude numeric(10,7);
ALTER TABLE orders ADD COLUMN IF NOT EXISTS delivery_longitude numeric(10,7);
ALTER TABLE orders ADD COLUMN IF NOT EXISTS delivery_slot_id uuid;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS delivery_charge numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS cod_fee numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS promise_date date;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS cancel_reason text;
ALTER TABLE orders DROP CONSTRAINT IF EXISTS orders_status_check;
ALTER TABLE orders ADD CONSTRAINT orders_status_check CHECK (status IN ('DRAFT', 'CONFIRMED', 'ALLOCATED', 'PARTIALLY_ALLOCATED', 'PICKED', 'PACKED', 'DISPATCHED', 'DELIVERED', 'PARTIALLY_DELIVERED', 'CLOSED', 'CANCELLED'));

-- Order lines: tax snapshot + delivery outcome split (S-E7.2/S-E7.5).
ALTER TABLE order_lines ADD COLUMN IF NOT EXISTS tax_rate_percent numeric(9,4);
ALTER TABLE order_lines ADD COLUMN IF NOT EXISTS hsn_code text;
ALTER TABLE order_lines ADD COLUMN IF NOT EXISTS qty_delivered numeric(18,4) NOT NULL DEFAULT 0;
ALTER TABLE order_lines ADD COLUMN IF NOT EXISTS qty_refused numeric(18,4) NOT NULL DEFAULT 0;
ALTER TABLE order_lines ADD COLUMN IF NOT EXISTS qty_damaged numeric(18,4) NOT NULL DEFAULT 0;

-- Fulfilments: pack record (S-E7.6) + partial status.
ALTER TABLE fulfilments ADD COLUMN IF NOT EXISTS carton_count integer;
ALTER TABLE fulfilments ADD COLUMN IF NOT EXISTS weight_kg numeric(18,4);
ALTER TABLE fulfilments ADD COLUMN IF NOT EXISTS dimensions text;
ALTER TABLE fulfilments ADD COLUMN IF NOT EXISTS pack_note text;
ALTER TABLE fulfilments DROP CONSTRAINT IF EXISTS fulfilments_status_check;
ALTER TABLE fulfilments ADD CONSTRAINT fulfilments_status_check CHECK (status IN ('DRAFT', 'PICKED', 'PACKED', 'DISPATCHED', 'DELIVERED', 'PARTIALLY_DELIVERED', 'CANCELLED'));
ALTER TABLE fulfilment_lines ADD COLUMN IF NOT EXISTS qty_picked numeric(18,4);
ALTER TABLE fulfilment_lines ADD COLUMN IF NOT EXISTS short_reason text;

-- Deliveries: rider, attempts, failure/RTO, POD evidence (S-E7.3–S-E7.5).
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS rider_id uuid;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS rider_name text;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS rider_phone text;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS attempt_count integer NOT NULL DEFAULT 0;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS failure_reason text;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS next_attempt_at timestamptz;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS pod_recipient_name text;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS pod_otp_verified boolean NOT NULL DEFAULT false;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS pod_otp_hash text;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS pod_otp_expires_at timestamptz;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS pod_signature_ref text;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS pod_photo_ref text;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS pod_latitude numeric(10,7);
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS pod_longitude numeric(10,7);
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS pod_captured_at timestamptz;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS pod_captured_by uuid;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS pod_idempotency_key text;
ALTER TABLE deliveries ADD COLUMN IF NOT EXISTS cod_amount_due numeric(18,2) NOT NULL DEFAULT 0;
ALTER TABLE deliveries DROP CONSTRAINT IF EXISTS deliveries_status_check;
ALTER TABLE deliveries ADD CONSTRAINT deliveries_status_check CHECK (status IN ('CREATED', 'IN_TRANSIT', 'OUT_FOR_DELIVERY', 'DELIVERED', 'PARTIALLY_DELIVERED', 'FAILED', 'RTO_INITIATED', 'RTO_RECEIVED'));

CREATE TABLE IF NOT EXISTS delivery_slots (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    store_id uuid, slot_date date NOT NULL, start_time time NOT NULL,
    end_time time NOT NULL, capacity integer NOT NULL CHECK (capacity > 0),
    booked_count integer NOT NULL DEFAULT 0 CHECK (booked_count >= 0),
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_delivery_slots_tenant_date ON delivery_slots (tenant_id, slot_date);

CREATE TABLE IF NOT EXISTS serviceable_areas (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    pincode text NOT NULL, store_id uuid, area_name text,
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_serviceable_areas_tenant_pincode ON serviceable_areas (tenant_id, pincode);

CREATE TABLE IF NOT EXISTS delivery_charge_rules (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    code text NOT NULL, flat_charge numeric(18,2) NOT NULL DEFAULT 0,
    free_above_amount numeric(18,2), cod_fee numeric(18,2) NOT NULL DEFAULT 0,
    per_km_charge numeric(18,2) NOT NULL DEFAULT 0,
    slot_surcharge numeric(18,2) NOT NULL DEFAULT 0,
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_delivery_charge_rules_tenant_code ON delivery_charge_rules (tenant_id, code);

CREATE TABLE IF NOT EXISTS order_invoices (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    order_id uuid NOT NULL REFERENCES orders (id), store_id uuid,
    invoice_number text NOT NULL, series text NOT NULL, serial bigint NOT NULL,
    status text NOT NULL CHECK (status IN ('ISSUED', 'CANCELLED', 'PARTIALLY_REFUNDED')),
    goods_total numeric(18,2) NOT NULL, taxable_amount numeric(18,2) NOT NULL,
    cgst_amount numeric(18,2) NOT NULL DEFAULT 0, sgst_amount numeric(18,2) NOT NULL DEFAULT 0,
    igst_amount numeric(18,2) NOT NULL DEFAULT 0,
    delivery_charge numeric(18,2) NOT NULL DEFAULT 0, cod_fee numeric(18,2) NOT NULL DEFAULT 0,
    grand_total numeric(18,2) NOT NULL, refunded_amount numeric(18,2) NOT NULL DEFAULT 0,
    payment_mode text NOT NULL DEFAULT 'PREPAID', place_of_supply text,
    issued_at timestamptz NOT NULL DEFAULT now(),
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE UNIQUE INDEX IF NOT EXISTS uq_order_invoices_serial ON order_invoices (tenant_id, store_id, series, serial);
CREATE INDEX IF NOT EXISTS idx_order_invoices_order ON order_invoices (order_id);

CREATE TABLE IF NOT EXISTS order_invoice_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    invoice_id uuid NOT NULL REFERENCES order_invoices (id),
    order_line_id uuid NOT NULL, sku_id uuid NOT NULL, hsn_code text,
    qty numeric(18,4) NOT NULL, unit_price numeric(18,2) NOT NULL,
    tax_rate_percent numeric(9,4) NOT NULL, taxable_amount numeric(18,2) NOT NULL,
    tax_amount numeric(18,2) NOT NULL, line_total numeric(18,2) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_order_invoice_lines_invoice ON order_invoice_lines (invoice_id);

CREATE TABLE IF NOT EXISTS dispatch_documents (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    fulfilment_id uuid NOT NULL REFERENCES fulfilments (id),
    order_id uuid NOT NULL, challan_number text NOT NULL, manifest_number text NOT NULL,
    vehicle_number text, driver_name text, driver_phone text, route_code text,
    carrier_code text, awb_number text, eway_status text NOT NULL DEFAULT 'NOT_CONFIGURED',
    gate_pass_number text,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE UNIQUE INDEX IF NOT EXISTS uq_dispatch_documents_fulfilment ON dispatch_documents (fulfilment_id);

CREATE TABLE IF NOT EXISTS delivery_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    delivery_id uuid NOT NULL REFERENCES deliveries (id),
    order_line_id uuid NOT NULL, sku_id uuid NOT NULL,
    qty_dispatched numeric(18,4) NOT NULL, qty_delivered numeric(18,4) NOT NULL DEFAULT 0,
    qty_refused numeric(18,4) NOT NULL DEFAULT 0, qty_damaged numeric(18,4) NOT NULL DEFAULT 0,
    note text,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    CHECK (qty_delivered + qty_refused + qty_damaged <= qty_dispatched));
CREATE INDEX IF NOT EXISTS idx_delivery_lines_delivery ON delivery_lines (delivery_id);

CREATE TABLE IF NOT EXISTS cod_collections (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    delivery_id uuid NOT NULL REFERENCES deliveries (id), order_id uuid NOT NULL,
    amount_due numeric(18,2) NOT NULL, amount_collected numeric(18,2) NOT NULL DEFAULT 0,
    status text NOT NULL CHECK (status IN ('DUE', 'COLLECTED', 'SHORT', 'SETTLED')),
    method text, reference text, collected_by uuid, collected_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE UNIQUE INDEX IF NOT EXISTS uq_cod_collections_delivery ON cod_collections (delivery_id);
CREATE INDEX IF NOT EXISTS idx_cod_collections_status ON cod_collections (status);

CREATE TABLE IF NOT EXISTS courier_settlements (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    courier text NOT NULL, remittance_reference text NOT NULL,
    expected_amount numeric(18,2) NOT NULL, remitted_amount numeric(18,2) NOT NULL,
    courier_charge_payable numeric(18,2) NOT NULL DEFAULT 0,
    status text NOT NULL CHECK (status IN ('DRAFT', 'MATCHED', 'SHORTAGE', 'APPROVED')),
    approved_by uuid,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_courier_settlements_tenant_ref ON courier_settlements (tenant_id, remittance_reference);

CREATE TABLE IF NOT EXISTS courier_settlement_lines (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    settlement_id uuid NOT NULL REFERENCES courier_settlements (id),
    cod_collection_id uuid NOT NULL, amount numeric(18,2) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_courier_settlement_lines_settlement ON courier_settlement_lines (settlement_id);

CREATE TABLE IF NOT EXISTS pickup_requests (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    order_id uuid NOT NULL REFERENCES orders (id), return_id uuid, delivery_id uuid,
    pickup_type text NOT NULL CHECK (pickup_type IN ('RETURN', 'EXCHANGE')),
    status text NOT NULL CHECK (status IN ('SCHEDULED', 'PICKED_UP', 'FAILED', 'CANCELLED')),
    slot_id uuid, address text, phone text, courier text, failure_reason text,
    picked_up_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_pickup_requests_status ON pickup_requests (status);

CREATE TABLE IF NOT EXISTS notification_logs (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    order_id uuid NOT NULL, channel text NOT NULL, template_code text NOT NULL,
    recipient text NOT NULL, status text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_notification_logs_order ON notification_logs (order_id);

CREATE TABLE IF NOT EXISTS channel_order_imports (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    channel_id uuid NOT NULL REFERENCES channels (id), external_order_id text NOT NULL,
    status text NOT NULL CHECK (status IN ('RECEIVED', 'MAPPING_REQUIRED', 'IMPORTED', 'REJECTED')),
    order_id uuid, mapping_note text, payload_json jsonb NOT NULL DEFAULT '{}',
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE UNIQUE INDEX IF NOT EXISTS uq_channel_order_imports_external ON channel_order_imports (tenant_id, channel_id, external_order_id);
CREATE INDEX IF NOT EXISTS idx_channel_order_imports_status ON channel_order_imports (status);

CREATE TABLE IF NOT EXISTS order_line_substitutions (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(), tenant_id uuid NOT NULL,
    order_line_id uuid NOT NULL REFERENCES order_lines (id),
    substitute_sku_id uuid NOT NULL, qty numeric(18,4) NOT NULL,
    reason text, approved_by uuid,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1);
CREATE INDEX IF NOT EXISTS idx_order_line_substitutions_line ON order_line_substitutions (order_line_id);

-- ============================================================================
-- C7 — storefront COD checkout (2026-12-21). No new tables: checkout
-- reuses orders/order_lines/delivery_slots/serviceable_areas/
-- delivery_charge_rules. Idempotency rides the existing UNIQUE
-- orders.idempotency_key (value scoped sf:{customerId}:{clientKey}).
-- These indexes only speed the checkout lookups; safe to re-run.
-- ============================================================================
CREATE INDEX IF NOT EXISTS idx_orders_customer_idempotency
    ON orders (customer_id, idempotency_key);
CREATE INDEX IF NOT EXISTS idx_delivery_slots_tenant_store_date
    ON delivery_slots (tenant_id, store_id, slot_date);
CREATE INDEX IF NOT EXISTS idx_serviceable_areas_tenant_store_pincode
    ON serviceable_areas (tenant_id, store_id, pincode);

-- Slice A (2026-12-26) append: storefront loyalty discount on orders.
ALTER TABLE orders ADD COLUMN IF NOT EXISTS loyalty_points_redeemed integer NOT NULL DEFAULT 0;
ALTER TABLE orders ADD COLUMN IF NOT EXISTS loyalty_discount numeric(18,2) NOT NULL DEFAULT 0;
