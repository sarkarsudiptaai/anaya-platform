-- ============================================================
-- Anaya Platform — Identity Service
-- Module: Identity & Organisation (D2 Module 01)
-- Database: anaya_identity
-- Source docs: D5 Data Model; R1-R4 ecosystem revisions;
--   M01 freeze draft (Option B, 2026-11-16); planning-steps PDF
--   (distributed microservices direction, 2026-11-17)
-- Ginesys: Unknown — to verify
-- PostgreSQL 16. DDL only — no seed data.
-- ============================================================

CREATE SCHEMA IF NOT EXISTS identity;
SET search_path TO identity;

-- ------------------------------------------------------------
-- tenants
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS tenants (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    code        text NOT NULL UNIQUE,
    name        text NOT NULL,
    subdomain   text UNIQUE,
    status      text NOT NULL CHECK (status IN ('ACTIVE', 'SUSPENDED', 'TRIAL')),
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE tenants IS 'One customer business on the platform; each tenant gets its own data.';
CREATE INDEX IF NOT EXISTS idx_tenants_status ON tenants (status);

-- ------------------------------------------------------------
-- organisations
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS organisations (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    legal_name  text,
    gstin       text,
    pan         text,
    status      text NOT NULL CHECK (status IN ('ACTIVE', 'INACTIVE')),
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
-- TO CONFIRM: legal_name
COMMENT ON TABLE organisations IS 'The legal company behind a tenant, with its tax registrations.';
CREATE INDEX IF NOT EXISTS idx_organisations_tenant_id ON organisations (tenant_id);

-- ------------------------------------------------------------
-- regions
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS regions (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    organisation_id uuid NOT NULL REFERENCES organisations (id),
    code            text NOT NULL,
    name            text NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE regions IS 'A geographic grouping of stores under one organisation.';
CREATE INDEX IF NOT EXISTS idx_regions_tenant_id ON regions (tenant_id);
CREATE INDEX IF NOT EXISTS idx_regions_organisation_id ON regions (organisation_id);

-- ------------------------------------------------------------
-- stores
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS stores (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    region_id   uuid REFERENCES regions (id),
    code        text NOT NULL,
    name        text NOT NULL,
    store_type  text NOT NULL CHECK (store_type IN ('HQ', 'STORE', 'WAREHOUSE')),
    status      text NOT NULL CHECK (status IN ('ACTIVE', 'INACTIVE')),
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE stores IS 'A head office, a retail store, or a warehouse.';
CREATE INDEX IF NOT EXISTS idx_stores_tenant_id ON stores (tenant_id);
CREATE INDEX IF NOT EXISTS idx_stores_region_id ON stores (region_id);

-- ------------------------------------------------------------
-- registers
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS registers (
    id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id     uuid NOT NULL,
    store_id      uuid NOT NULL REFERENCES stores (id),
    code          text NOT NULL,
    name          text NOT NULL,
    opening_cash  numeric(18,2) NOT NULL DEFAULT 0,
    status        text NOT NULL CHECK (status IN ('ACTIVE', 'INACTIVE')),
    created_at    timestamptz NOT NULL DEFAULT now(),
    updated_at    timestamptz NOT NULL DEFAULT now(),
    created_by    uuid,
    updated_by    uuid,
    version       integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, store_id, code)
);
-- Demo opening cash 5000 is example data only, not a default.
COMMENT ON TABLE registers IS 'A till or point-of-sale register inside a store.';
CREATE INDEX IF NOT EXISTS idx_registers_tenant_id ON registers (tenant_id);
CREATE INDEX IF NOT EXISTS idx_registers_store_id ON registers (store_id);

-- ------------------------------------------------------------
-- users
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS users (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    email       text NOT NULL UNIQUE,
    full_name   text,
    phone       text,
    status      text NOT NULL CHECK (status IN ('ACTIVE', 'INACTIVE', 'INVITED')),
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE users IS 'A person who can sign in to the platform.';
CREATE INDEX IF NOT EXISTS idx_users_tenant_id ON users (tenant_id);

-- ------------------------------------------------------------
-- roles
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS roles (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    code        text NOT NULL,
    name        text NOT NULL,
    description text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
-- 4 roles in concept: Owner/Admin, Store Manager, Cashier, Stock Keeper — structure only, no seed rows.
COMMENT ON TABLE roles IS 'A named job role that groups permissions together.';
CREATE INDEX IF NOT EXISTS idx_roles_tenant_id ON roles (tenant_id);

-- ------------------------------------------------------------
-- permissions
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS permissions (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    code        text NOT NULL UNIQUE,
    name        text NOT NULL,
    module      text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE permissions IS 'One thing a role is allowed to do, in one module.';
CREATE INDEX IF NOT EXISTS idx_permissions_tenant_id ON permissions (tenant_id);
CREATE INDEX IF NOT EXISTS idx_permissions_module ON permissions (module);

-- ------------------------------------------------------------
-- role_permissions (junction)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS role_permissions (
    id              uuid NOT NULL DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    role_id         uuid NOT NULL REFERENCES roles (id),
    permission_id   uuid NOT NULL REFERENCES permissions (id),
    created_at      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (role_id, permission_id)
);
COMMENT ON TABLE role_permissions IS 'Which permissions belong to which role.';
CREATE INDEX IF NOT EXISTS idx_role_permissions_tenant_id ON role_permissions (tenant_id);
CREATE INDEX IF NOT EXISTS idx_role_permissions_permission_id ON role_permissions (permission_id);

-- ------------------------------------------------------------
-- user_roles (junction)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS user_roles (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    user_id     uuid NOT NULL REFERENCES users (id),
    role_id     uuid NOT NULL REFERENCES roles (id),
    created_at  timestamptz NOT NULL DEFAULT now(),
    UNIQUE (user_id, role_id)
);
COMMENT ON TABLE user_roles IS 'Which roles a user has.';
CREATE INDEX IF NOT EXISTS idx_user_roles_tenant_id ON user_roles (tenant_id);
CREATE INDEX IF NOT EXISTS idx_user_roles_user_id ON user_roles (user_id);
CREATE INDEX IF NOT EXISTS idx_user_roles_role_id ON user_roles (role_id);

-- ------------------------------------------------------------
-- user_stores (junction)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS user_stores (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    user_id     uuid NOT NULL REFERENCES users (id),
    store_id    uuid NOT NULL REFERENCES stores (id),
    created_at  timestamptz NOT NULL DEFAULT now(),
    UNIQUE (user_id, store_id)
);
COMMENT ON TABLE user_stores IS 'Which stores a user is allowed to work in.';
CREATE INDEX IF NOT EXISTS idx_user_stores_tenant_id ON user_stores (tenant_id);
CREATE INDEX IF NOT EXISTS idx_user_stores_user_id ON user_stores (user_id);
CREATE INDEX IF NOT EXISTS idx_user_stores_store_id ON user_stores (store_id);

-- ------------------------------------------------------------
-- approval_limits
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS approval_limits (
    id               uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id        uuid NOT NULL,
    role_id          uuid NOT NULL REFERENCES roles (id),
    document_type    text NOT NULL,
    max_amount       numeric(18,2),
    requires_checker boolean NOT NULL DEFAULT true,
    created_at       timestamptz NOT NULL DEFAULT now(),
    updated_at       timestamptz NOT NULL DEFAULT now(),
    created_by       uuid,
    updated_by       uuid,
    version          integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, role_id, document_type)
);
COMMENT ON TABLE approval_limits IS 'How much one role may approve on its own for each document type.';
CREATE INDEX IF NOT EXISTS idx_approval_limits_tenant_id ON approval_limits (tenant_id);
CREATE INDEX IF NOT EXISTS idx_approval_limits_role_id ON approval_limits (role_id);

-- ------------------------------------------------------------
-- outbox_events (transactional outbox)
-- ------------------------------------------------------------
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
COMMENT ON TABLE outbox_events IS 'Events waiting to be published to other services; written in the same transaction as the change.';
CREATE INDEX IF NOT EXISTS idx_outbox_events_tenant_id ON outbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_outbox_events_status ON outbox_events (status);
CREATE INDEX IF NOT EXISTS idx_outbox_events_aggregate ON outbox_events (aggregate_type, aggregate_id);

-- ------------------------------------------------------------
-- inbox_events (idempotent consumer log)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inbox_events (
    event_id     text PRIMARY KEY,
    tenant_id    uuid NOT NULL,
    received_at  timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz,
    status       text NOT NULL CHECK (status IN ('RECEIVED', 'PROCESSED', 'FAILED'))
);
COMMENT ON TABLE inbox_events IS 'Events received from other services, kept so each one is processed only once.';
CREATE INDEX IF NOT EXISTS idx_inbox_events_tenant_id ON inbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_inbox_events_status ON inbox_events (status);

-- ============================================================
-- Slice 11 (2026-12-20) domain-agnostic platform (E9): tenant config/flags,
-- labels, numbering, approval chains, workflows, reference data, calendar,
-- templates, data scopes, config audit. Idempotent; run once on existing DBs.
-- ============================================================
SET search_path TO identity;
CREATE TABLE IF NOT EXISTS tenant_settings (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    setting_key text NOT NULL, category text NOT NULL DEFAULT 'GENERAL',
    value_type text NOT NULL CHECK (value_type IN ('BOOL','INT','DECIMAL','STRING','JSON')),
    setting_value text NOT NULL, store_id uuid, is_feature_flag boolean NOT NULL DEFAULT false,
    description text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_tenant_settings_key_store ON tenant_settings (tenant_id, setting_key, store_id);
CREATE TABLE IF NOT EXISTS terminology_labels (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    label_key text NOT NULL, locale text NOT NULL DEFAULT 'en', label text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_terminology_labels ON terminology_labels (tenant_id, label_key, locale);
CREATE TABLE IF NOT EXISTS numbering_series (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    document_type text NOT NULL, store_id uuid, prefix text NOT NULL DEFAULT '',
    suffix text NOT NULL DEFAULT '', padding integer NOT NULL DEFAULT 6,
    reset_policy text NOT NULL DEFAULT 'FISCAL_YEAR' CHECK (reset_policy IN ('NEVER','FISCAL_YEAR','MONTHLY')),
    period_key text, next_number bigint NOT NULL DEFAULT 1,
    offline_block_size integer NOT NULL DEFAULT 50, is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_numbering_series ON numbering_series (tenant_id, document_type, store_id);
CREATE TABLE IF NOT EXISTS numbering_allocations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    series_id uuid NOT NULL, document_type text NOT NULL, store_id uuid,
    period_key text NOT NULL, from_number bigint NOT NULL, to_number bigint NOT NULL,
    used_up_to bigint, purpose text NOT NULL DEFAULT 'ISSUE', device_ref text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_numbering_allocations ON numbering_allocations (tenant_id, series_id, period_key);
CREATE TABLE IF NOT EXISTS approval_chains (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    document_type text NOT NULL, min_amount numeric(18,2) NOT NULL DEFAULT 0,
    max_amount numeric(18,2), mode text NOT NULL DEFAULT 'ORDERED' CHECK (mode IN ('ORDERED','PARALLEL')),
    sla_hours integer NOT NULL DEFAULT 48, is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS approval_steps (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    chain_id uuid NOT NULL, sequence integer NOT NULL, role_code text, permission_code text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_approval_steps ON approval_steps (tenant_id, chain_id, sequence);
CREATE TABLE IF NOT EXISTS approval_requests (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    chain_id uuid, document_type text NOT NULL, document_id text NOT NULL,
    amount numeric(18,2) NOT NULL DEFAULT 0, requested_by uuid NOT NULL,
    status text NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING','APPROVED','REJECTED','CANCELLED')),
    mode text NOT NULL DEFAULT 'ORDERED', current_step integer NOT NULL DEFAULT 1,
    total_steps integer NOT NULL DEFAULT 1, due_at timestamptz NOT NULL,
    delegate_to_user_id uuid, reason text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_approval_requests ON approval_requests (tenant_id, status, due_at);
CREATE TABLE IF NOT EXISTS approval_actions (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    request_id uuid NOT NULL, step_sequence integer NOT NULL, actor_id uuid NOT NULL,
    decision text NOT NULL, reason text, was_delegated boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS workflow_definitions (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    document_type text NOT NULL, version_no integer NOT NULL DEFAULT 1,
    status text NOT NULL DEFAULT 'DRAFT' CHECK (status IN ('DRAFT','ACTIVE','RETIRED')),
    definition_json jsonb NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_workflow_definitions ON workflow_definitions (tenant_id, document_type, version_no);
CREATE TABLE IF NOT EXISTS reference_codes (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    list_code text NOT NULL, code text NOT NULL, label text NOT NULL,
    sort_order integer NOT NULL DEFAULT 0, is_active boolean NOT NULL DEFAULT true,
    is_system boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_reference_codes ON reference_codes (tenant_id, list_code, code);
CREATE TABLE IF NOT EXISTS tenant_calendars (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    fiscal_year_start_month integer NOT NULL DEFAULT 4, currency_code text NOT NULL DEFAULT 'INR',
    rounding_places integer NOT NULL DEFAULT 2, rounding_mode text NOT NULL DEFAULT 'HALF_UP',
    time_zone_id text NOT NULL DEFAULT 'Asia/Kolkata', language_code text NOT NULL DEFAULT 'en',
    period_lock_date date,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_tenant_calendars ON tenant_calendars (tenant_id);
CREATE TABLE IF NOT EXISTS fiscal_periods (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    code text NOT NULL, starts_on date NOT NULL, ends_on date NOT NULL,
    status text NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN','CLOSED','LOCKED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_fiscal_periods ON fiscal_periods (tenant_id, code);
CREATE TABLE IF NOT EXISTS tenant_template_applications (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    template_code text NOT NULL, template_version integer NOT NULL,
    applied_by uuid NOT NULL, summary text NOT NULL DEFAULT '',
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS platform_config_audit (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    entity_type text NOT NULL, entity_key text NOT NULL, action text NOT NULL,
    actor_id uuid, before_value text, after_value text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE TABLE IF NOT EXISTS user_data_scopes (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    user_id uuid NOT NULL, scope_type text NOT NULL CHECK (scope_type IN ('STORE','REGION','WAREHOUSE')),
    scope_id uuid NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_user_data_scopes ON user_data_scopes (tenant_id, user_id, scope_type, scope_id);

-- Slice 13 (S-E14.9): store trading profile for K03 LFL (open/close dates)
-- and K10 sales/sq ft (selling area). Nullable: unknown stays unknown.
SET search_path TO identity;
ALTER TABLE stores ADD COLUMN IF NOT EXISTS opened_on date;
ALTER TABLE stores ADD COLUMN IF NOT EXISTS closed_on date;
ALTER TABLE stores ADD COLUMN IF NOT EXISTS selling_area_sq_ft numeric(18,2);
