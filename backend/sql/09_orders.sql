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
CREATE TABLE channels (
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

CREATE INDEX idx_channels_tenant ON channels (tenant_id);

-- ----------------------------------------------------------------------------
-- B2B customers: wholesale and franchise buyers, with a credit limit.
-- -- TO CONFIRM: payment terms and credit limits per buyer (M01 SUP rows).
-- ----------------------------------------------------------------------------
CREATE TABLE b2b_customers (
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

CREATE INDEX idx_b2b_customers_tenant ON b2b_customers (tenant_id);
CREATE INDEX idx_b2b_customers_status ON b2b_customers (status);

-- ----------------------------------------------------------------------------
-- Orders: one customer order across any channel (states O-1–O-10).
-- ----------------------------------------------------------------------------
CREATE TABLE orders (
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

CREATE INDEX idx_orders_tenant ON orders (tenant_id);
CREATE INDEX idx_orders_channel ON orders (channel_id);
CREATE INDEX idx_orders_b2b_customer ON orders (b2b_customer_id);
CREATE INDEX idx_orders_customer ON orders (customer_id);
CREATE INDEX idx_orders_status ON orders (status);

-- ----------------------------------------------------------------------------
-- Order lines: one SKU per line, with allocated and fulfilled quantities
-- tracked separately so a partial fulfilment stays visible.
-- ----------------------------------------------------------------------------
CREATE TABLE order_lines (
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

CREATE INDEX idx_order_lines_tenant ON order_lines (tenant_id);
CREATE INDEX idx_order_lines_order ON order_lines (order_id);
CREATE INDEX idx_order_lines_sku ON order_lines (sku_id);

-- ----------------------------------------------------------------------------
-- Credit checks: the B2B credit gate (ATP-13) runs before any stock is
-- reserved for a wholesale order. A BLOCKED result holds the order.
-- ----------------------------------------------------------------------------
CREATE TABLE credit_checks (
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

CREATE INDEX idx_credit_checks_tenant ON credit_checks (tenant_id);
CREATE INDEX idx_credit_checks_b2b_customer ON credit_checks (b2b_customer_id);
CREATE INDEX idx_credit_checks_order ON credit_checks (order_id);

-- ----------------------------------------------------------------------------
-- Fulfilments: picking, packing and dispatch of an order (Process T).
-- ----------------------------------------------------------------------------
CREATE TABLE fulfilments (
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

CREATE INDEX idx_fulfilments_tenant ON fulfilments (tenant_id);
CREATE INDEX idx_fulfilments_order ON fulfilments (order_id);
CREATE INDEX idx_fulfilments_status ON fulfilments (status);

-- ----------------------------------------------------------------------------
-- Fulfilment lines: which order lines, and how much of each, a fulfilment
-- covers. Junction table: id, FKs, tenant and created date only.
-- ----------------------------------------------------------------------------
CREATE TABLE fulfilment_lines (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    fulfilment_id   uuid NOT NULL REFERENCES fulfilments (id),
    order_line_id   uuid NOT NULL REFERENCES order_lines (id),
    qty             numeric(18,4) NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE fulfilment_lines IS 'Which order lines a fulfilment covers, and how much of each.';

CREATE INDEX idx_fulfilment_lines_tenant ON fulfilment_lines (tenant_id);
CREATE INDEX idx_fulfilment_lines_fulfilment ON fulfilment_lines (fulfilment_id);
CREATE INDEX idx_fulfilment_lines_order_line ON fulfilment_lines (order_line_id);

-- ----------------------------------------------------------------------------
-- Deliveries: courier handover and delivery tracking for a fulfilment.
-- ----------------------------------------------------------------------------
CREATE TABLE deliveries (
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

CREATE INDEX idx_deliveries_tenant ON deliveries (tenant_id);
CREATE INDEX idx_deliveries_fulfilment ON deliveries (fulfilment_id);
CREATE INDEX idx_deliveries_status ON deliveries (status);

-- ----------------------------------------------------------------------------
-- Outbox: events this service publishes to other services (transactional
-- outbox pattern). A relay reads PENDING rows and publishes them.
-- ----------------------------------------------------------------------------
CREATE TABLE outbox_events (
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

CREATE INDEX idx_outbox_events_tenant ON outbox_events (tenant_id);
CREATE INDEX idx_outbox_events_status ON outbox_events (status);
CREATE INDEX idx_outbox_events_aggregate ON outbox_events (aggregate_type, aggregate_id);

-- ----------------------------------------------------------------------------
-- Inbox: events received from other services, processed once (event_id is
-- the idempotency key for incoming events).
-- ----------------------------------------------------------------------------
CREATE TABLE inbox_events (
    event_id    text PRIMARY KEY,
    tenant_id   uuid NOT NULL,
    received_at timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz,
    status      text NOT NULL
);
COMMENT ON TABLE inbox_events IS 'Events received from other services, each processed once.';

CREATE INDEX idx_inbox_events_tenant ON inbox_events (tenant_id);
CREATE INDEX idx_inbox_events_status ON inbox_events (status);
