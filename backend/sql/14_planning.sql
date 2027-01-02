-- ============================================================================
-- Service: Planning
-- Module: Planning, Forecasting & Replenishment (Module 14 / D9 Phase 7)
-- Database: anaya_planning
-- Source docs: D2/D3 Module & Process Matrices (Process A Plan-to-Procure),
--   D8 Reporting & KPI Catalog (K47 forecast accuracy: WAPE + Bias, never
--   MAPE alone), R4 Settle/Analyze/Learn (Forecast Evaluation & Replan
--   L01-L11), D9 Roadmap (RQ-01-RQ-05).
-- Ginesys: Unknown — to verify.
-- Conventions: snake_case, plural table names; PK id uuid DEFAULT
--   gen_random_uuid(); money numeric(18,2); quantities numeric(18,4);
--   rates numeric(5,2); timestamps timestamptz. Foreign keys only within
--   this file. Cross-service references are plain uuid columns.
-- ============================================================================

CREATE SCHEMA IF NOT EXISTS planning;
SET search_path TO planning;

-- ---------------------------------------------------------------------------
-- plans: sales, OTB and assortment plans per period.
-- -- TO CONFIRM: period naming and store list come from the master-data
--    freeze; nothing is seeded here.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS plans (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    plan_type text NOT NULL CHECK (plan_type IN ('SALES', 'OTB', 'ASSORTMENT')),
    period text NOT NULL,
    store_id uuid, -- references master_data.stores, no FK across services
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT', 'APPROVED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE plans IS 'Sales, OTB and assortment plans per period.';

CREATE INDEX IF NOT EXISTS idx_plans_tenant_id ON plans (tenant_id);
CREATE INDEX IF NOT EXISTS idx_plans_store_id ON plans (store_id);

-- ---------------------------------------------------------------------------
-- forecasts: forecast and actual quantity per SKU, store and period.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS forecasts (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL, -- references master_data.skus, no FK across services
    store_id uuid NOT NULL, -- references master_data.stores, no FK across services
    period text NOT NULL,
    forecast_qty numeric(18,4) NOT NULL,
    actual_qty numeric(18,4),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, sku_id, store_id, period)
);
COMMENT ON TABLE forecasts IS 'Forecast and actual quantity per SKU, store and period.';

CREATE INDEX IF NOT EXISTS idx_forecasts_tenant_id ON forecasts (tenant_id);
CREATE INDEX IF NOT EXISTS idx_forecasts_sku_id ON forecasts (sku_id);
CREATE INDEX IF NOT EXISTS idx_forecasts_store_id ON forecasts (store_id);

-- ---------------------------------------------------------------------------
-- forecast_evaluations: accuracy of a forecast, per K47.
-- K47: WAPE = SUM(|actual - forecast|) / SUM(actual) * 100;
--      Bias = SUM(forecast - actual) / SUM(actual) * 100.
-- Never MAPE alone on near-zero sellers.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS forecast_evaluations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    forecast_id uuid NOT NULL REFERENCES forecasts (id),
    wape numeric(8,4) NOT NULL,
    bias numeric(8,4) NOT NULL,
    evaluated_at timestamptz NOT NULL DEFAULT now(),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE forecast_evaluations IS 'Forecast accuracy per K47: WAPE and Bias, never MAPE alone.';

CREATE INDEX IF NOT EXISTS idx_forecast_evaluations_tenant_id ON forecast_evaluations (tenant_id);
CREATE INDEX IF NOT EXISTS idx_forecast_evaluations_forecast_id ON forecast_evaluations (forecast_id);

-- ---------------------------------------------------------------------------
-- replenishment_suggestions: system-suggested replenishment quantities.
-- Approval creates a follow-on purchase order; suggestions never order
-- stock by themselves.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS replenishment_suggestions (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL, -- references master_data.skus, no FK across services
    store_id uuid NOT NULL, -- references master_data.stores, no FK across services
    suggested_qty numeric(18,4) NOT NULL,
    reason text,
    status text NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'APPROVED', 'REJECTED', 'ORDERED')),
    approved_by uuid,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE replenishment_suggestions IS 'Suggested replenishment quantities, approved or rejected by a person.';

CREATE INDEX IF NOT EXISTS idx_replenishment_suggestions_tenant_id ON replenishment_suggestions (tenant_id);
CREATE INDEX IF NOT EXISTS idx_replenishment_suggestions_sku_id ON replenishment_suggestions (sku_id);
CREATE INDEX IF NOT EXISTS idx_replenishment_suggestions_store_id ON replenishment_suggestions (store_id);

-- ---------------------------------------------------------------------------
-- otb_budgets: open-to-buy budgets per period and category.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS otb_budgets (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    period text NOT NULL,
    category_id uuid, -- references master_data.categories, no FK across services
    budget_amount numeric(18,2) NOT NULL,
    spent_amount numeric(18,2) NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE otb_budgets IS 'Open-to-buy budgets per period and category.';

CREATE INDEX IF NOT EXISTS idx_otb_budgets_tenant_id ON otb_budgets (tenant_id);
CREATE INDEX IF NOT EXISTS idx_otb_budgets_category_id ON otb_budgets (category_id);

-- ---------------------------------------------------------------------------
-- assortments: which SKUs are listed at which store, and from when.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS assortments (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    store_id uuid NOT NULL, -- references master_data.stores, no FK across services
    sku_id uuid NOT NULL, -- references master_data.skus, no FK across services
    status text NOT NULL DEFAULT 'LISTED' CHECK (status IN ('LISTED', 'DELISTED')),
    effective_from date NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, store_id, sku_id)
);
COMMENT ON TABLE assortments IS 'Which SKUs are listed at which store, and from when.';

CREATE INDEX IF NOT EXISTS idx_assortments_tenant_id ON assortments (tenant_id);
CREATE INDEX IF NOT EXISTS idx_assortments_store_id ON assortments (store_id);
CREATE INDEX IF NOT EXISTS idx_assortments_sku_id ON assortments (sku_id);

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

-- Slice 8 (2026-12-20): replenishment parameters + suggestion linkage. Run once on existing DBs.
CREATE TABLE IF NOT EXISTS replenishment_parameters (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, sku_id uuid NOT NULL, store_id uuid NOT NULL,
    reorder_point_qty numeric(18,4) NOT NULL DEFAULT 0,
    min_qty numeric(18,4) NOT NULL DEFAULT 0,
    max_qty numeric(18,4) NOT NULL,
    safety_stock_qty numeric(18,4) NOT NULL DEFAULT 0,
    lead_time_days integer NOT NULL DEFAULT 0,
    presentation_qty numeric(18,4) NOT NULL DEFAULT 0,
    source_kind text NOT NULL DEFAULT 'PO' CHECK (source_kind IN ('PO','TRANSFER')),
    supplier_id uuid, from_store_id uuid,
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, sku_id, store_id)
);
ALTER TABLE replenishment_suggestions ADD COLUMN IF NOT EXISTS source_kind text NOT NULL DEFAULT 'PO';
ALTER TABLE replenishment_suggestions ADD COLUMN IF NOT EXISTS supplier_id uuid;
ALTER TABLE replenishment_suggestions ADD COLUMN IF NOT EXISTS from_store_id uuid;
ALTER TABLE replenishment_suggestions ADD COLUMN IF NOT EXISTS parameter_id uuid;
ALTER TABLE replenishment_suggestions ADD COLUMN IF NOT EXISTS linked_document_id uuid;
ALTER TABLE replenishment_suggestions ADD COLUMN IF NOT EXISTS atp_at_signal numeric(18,4);
ALTER TABLE replenishment_suggestions ADD COLUMN IF NOT EXISTS in_transit_at_signal numeric(18,4);

-- Slice 13 (S-E14.1-S-E14.4): deterministic planning engines. Run once on existing DBs.
SET search_path TO planning;
CREATE TABLE IF NOT EXISTS demand_actuals (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, sku_id uuid NOT NULL, store_id uuid NOT NULL,
    period text NOT NULL,
    source text NOT NULL CHECK (source IN ('POS', 'ORDERS', 'RETURNS', 'PRODUCTION')),
    qty numeric(18,4) NOT NULL, source_document_key text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, source_document_key)
);
CREATE INDEX IF NOT EXISTS idx_demand_actuals_key ON demand_actuals (tenant_id, sku_id, store_id, period);
CREATE TABLE IF NOT EXISTS forecast_runs (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, sku_id uuid NOT NULL, store_id uuid NOT NULL,
    method text NOT NULL, parameters_json jsonb NOT NULL DEFAULT '{}'::jsonb,
    horizon_periods integer NOT NULL, history_periods integer NOT NULL,
    explain text NOT NULL DEFAULT '', run_by uuid NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS planning_calendar_periods (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, code text NOT NULL,
    granularity text NOT NULL CHECK (granularity IN ('WEEK', 'MONTH')),
    starts_on date NOT NULL, ends_on date NOT NULL, is_open boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
CREATE TABLE IF NOT EXISTS otb_commitments (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, otb_budget_id uuid NOT NULL REFERENCES otb_budgets (id),
    purchase_order_id uuid NOT NULL, amount numeric(18,2) NOT NULL,
    status text NOT NULL DEFAULT 'COMMITTED' CHECK (status IN ('COMMITTED', 'RELEASED')),
    decision text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_otb_commitments_budget ON otb_commitments (tenant_id, otb_budget_id, status);
