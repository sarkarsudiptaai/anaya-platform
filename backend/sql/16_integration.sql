-- ============================================================================
-- Service: Integration
-- Module: External Integrations, Webhooks & Import/Export (Module 16)
-- Database: anaya_integration
-- Source docs: D6 Software Architecture (integration gateway, transactional
--   outbox/inbox), Anaya Module Integration & Sync Map (7 external
--   integration points: payment gateway, marketplace/OMS, logistics/courier,
--   e-invoice/e-way, bank, SSO/identity, import/export), D9 Roadmap.
-- Ginesys: Unknown — to verify.
-- Conventions: snake_case, plural table names; PK id uuid DEFAULT
--   gen_random_uuid(); money numeric(18,2); quantities numeric(18,4);
--   rates numeric(5,2); timestamps timestamptz. Foreign keys only within
--   this file. Cross-service references are plain uuid columns.
-- ============================================================================

CREATE SCHEMA IF NOT EXISTS integration;
SET search_path TO integration;

-- ---------------------------------------------------------------------------
-- external_systems: third-party systems this platform talks to.
-- -- TO CONFIRM: vendor names, base URLs and credentials come from the
--    integration setup; no vendor is named or configured here.
-- ---------------------------------------------------------------------------
CREATE TABLE external_systems (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    code text NOT NULL,
    name text NOT NULL,
    system_type text NOT NULL CHECK (system_type IN ('PAYMENT', 'MARKETPLACE', 'LOGISTICS', 'EINVOICE', 'BANK', 'SSO')),
    base_url text,
    status text NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'INACTIVE')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE external_systems IS 'Third-party systems this platform talks to.';

CREATE INDEX idx_external_systems_tenant_id ON external_systems (tenant_id);

-- ---------------------------------------------------------------------------
-- integration_configs: configuration for an external system.
-- Secrets are stored as secret references only, never as raw secret values.
-- ---------------------------------------------------------------------------
CREATE TABLE integration_configs (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    external_system_id uuid NOT NULL REFERENCES external_systems (id),
    config_key text NOT NULL,
    config_value text,
    is_secret boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, external_system_id, config_key)
);
COMMENT ON TABLE integration_configs IS 'Configuration for an external system; secrets as references only.';

CREATE INDEX idx_integration_configs_tenant_id ON integration_configs (tenant_id);
CREATE INDEX idx_integration_configs_external_system_id ON integration_configs (external_system_id);

-- ---------------------------------------------------------------------------
-- webhooks: outbound webhook subscriptions per external system.
-- ---------------------------------------------------------------------------
CREATE TABLE webhooks (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    external_system_id uuid NOT NULL REFERENCES external_systems (id),
    event_type text NOT NULL,
    target_url text NOT NULL,
    status text NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'INACTIVE')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE webhooks IS 'Outbound webhook subscriptions per external system.';

CREATE INDEX idx_webhooks_tenant_id ON webhooks (tenant_id);
CREATE INDEX idx_webhooks_external_system_id ON webhooks (external_system_id);

-- ---------------------------------------------------------------------------
-- webhook_deliveries: delivery attempts for a webhook.
-- ---------------------------------------------------------------------------
CREATE TABLE webhook_deliveries (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    webhook_id uuid NOT NULL REFERENCES webhooks (id),
    payload jsonb NOT NULL,
    status text NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'DELIVERED', 'FAILED')),
    attempts integer NOT NULL DEFAULT 0,
    last_error text,
    delivered_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE webhook_deliveries IS 'Delivery attempts for a webhook, with retry count and last error.';

CREATE INDEX idx_webhook_deliveries_tenant_id ON webhook_deliveries (tenant_id);
CREATE INDEX idx_webhook_deliveries_webhook_id ON webhook_deliveries (webhook_id);
CREATE INDEX idx_webhook_deliveries_status ON webhook_deliveries (status);

-- ---------------------------------------------------------------------------
-- import_jobs: bulk import jobs (masters or transactions from a file).
-- ---------------------------------------------------------------------------
CREATE TABLE import_jobs (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    source text NOT NULL,
    entity_type text NOT NULL,
    status text NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'RUNNING', 'COMPLETED', 'FAILED')),
    total_rows integer NOT NULL DEFAULT 0,
    processed_rows integer NOT NULL DEFAULT 0,
    failed_rows integer NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE import_jobs IS 'Bulk import jobs, with row counts by outcome.';

CREATE INDEX idx_import_jobs_tenant_id ON import_jobs (tenant_id);

-- ---------------------------------------------------------------------------
-- export_jobs: bulk export jobs (masters or reports to a file).
-- ---------------------------------------------------------------------------
CREATE TABLE export_jobs (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    entity_type text NOT NULL,
    status text NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'RUNNING', 'COMPLETED', 'FAILED')),
    file_location text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE export_jobs IS 'Bulk export jobs, with the file location when done.';

CREATE INDEX idx_export_jobs_tenant_id ON export_jobs (tenant_id);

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
