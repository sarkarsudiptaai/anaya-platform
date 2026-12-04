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
CREATE TABLE tenants (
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
CREATE INDEX idx_tenants_status ON tenants (status);

-- ------------------------------------------------------------
-- organisations
-- ------------------------------------------------------------
CREATE TABLE organisations (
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
CREATE INDEX idx_organisations_tenant_id ON organisations (tenant_id);

-- ------------------------------------------------------------
-- regions
-- ------------------------------------------------------------
CREATE TABLE regions (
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
CREATE INDEX idx_regions_tenant_id ON regions (tenant_id);
CREATE INDEX idx_regions_organisation_id ON regions (organisation_id);

-- ------------------------------------------------------------
-- stores
-- ------------------------------------------------------------
CREATE TABLE stores (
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
CREATE INDEX idx_stores_tenant_id ON stores (tenant_id);
CREATE INDEX idx_stores_region_id ON stores (region_id);

-- ------------------------------------------------------------
-- registers
-- ------------------------------------------------------------
CREATE TABLE registers (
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
CREATE INDEX idx_registers_tenant_id ON registers (tenant_id);
CREATE INDEX idx_registers_store_id ON registers (store_id);

-- ------------------------------------------------------------
-- users
-- ------------------------------------------------------------
CREATE TABLE users (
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
CREATE INDEX idx_users_tenant_id ON users (tenant_id);

-- ------------------------------------------------------------
-- roles
-- ------------------------------------------------------------
CREATE TABLE roles (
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
CREATE INDEX idx_roles_tenant_id ON roles (tenant_id);

-- ------------------------------------------------------------
-- permissions
-- ------------------------------------------------------------
CREATE TABLE permissions (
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
CREATE INDEX idx_permissions_tenant_id ON permissions (tenant_id);
CREATE INDEX idx_permissions_module ON permissions (module);

-- ------------------------------------------------------------
-- role_permissions (junction)
-- ------------------------------------------------------------
CREATE TABLE role_permissions (
    id              uuid NOT NULL DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    role_id         uuid NOT NULL REFERENCES roles (id),
    permission_id   uuid NOT NULL REFERENCES permissions (id),
    created_at      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (role_id, permission_id)
);
COMMENT ON TABLE role_permissions IS 'Which permissions belong to which role.';
CREATE INDEX idx_role_permissions_tenant_id ON role_permissions (tenant_id);
CREATE INDEX idx_role_permissions_permission_id ON role_permissions (permission_id);

-- ------------------------------------------------------------
-- user_roles (junction)
-- ------------------------------------------------------------
CREATE TABLE user_roles (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    user_id     uuid NOT NULL REFERENCES users (id),
    role_id     uuid NOT NULL REFERENCES roles (id),
    created_at  timestamptz NOT NULL DEFAULT now(),
    UNIQUE (user_id, role_id)
);
COMMENT ON TABLE user_roles IS 'Which roles a user has.';
CREATE INDEX idx_user_roles_tenant_id ON user_roles (tenant_id);
CREATE INDEX idx_user_roles_user_id ON user_roles (user_id);
CREATE INDEX idx_user_roles_role_id ON user_roles (role_id);

-- ------------------------------------------------------------
-- user_stores (junction)
-- ------------------------------------------------------------
CREATE TABLE user_stores (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    user_id     uuid NOT NULL REFERENCES users (id),
    store_id    uuid NOT NULL REFERENCES stores (id),
    created_at  timestamptz NOT NULL DEFAULT now(),
    UNIQUE (user_id, store_id)
);
COMMENT ON TABLE user_stores IS 'Which stores a user is allowed to work in.';
CREATE INDEX idx_user_stores_tenant_id ON user_stores (tenant_id);
CREATE INDEX idx_user_stores_user_id ON user_stores (user_id);
CREATE INDEX idx_user_stores_store_id ON user_stores (store_id);

-- ------------------------------------------------------------
-- approval_limits
-- ------------------------------------------------------------
CREATE TABLE approval_limits (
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
CREATE INDEX idx_approval_limits_tenant_id ON approval_limits (tenant_id);
CREATE INDEX idx_approval_limits_role_id ON approval_limits (role_id);

-- ------------------------------------------------------------
-- outbox_events (transactional outbox)
-- ------------------------------------------------------------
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
COMMENT ON TABLE outbox_events IS 'Events waiting to be published to other services; written in the same transaction as the change.';
CREATE INDEX idx_outbox_events_tenant_id ON outbox_events (tenant_id);
CREATE INDEX idx_outbox_events_status ON outbox_events (status);
CREATE INDEX idx_outbox_events_aggregate ON outbox_events (aggregate_type, aggregate_id);

-- ------------------------------------------------------------
-- inbox_events (idempotent consumer log)
-- ------------------------------------------------------------
CREATE TABLE inbox_events (
    event_id     text PRIMARY KEY,
    tenant_id    uuid NOT NULL,
    received_at  timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz,
    status       text NOT NULL CHECK (status IN ('RECEIVED', 'PROCESSED', 'FAILED'))
);
COMMENT ON TABLE inbox_events IS 'Events received from other services, kept so each one is processed only once.';
CREATE INDEX idx_inbox_events_tenant_id ON inbox_events (tenant_id);
CREATE INDEX idx_inbox_events_status ON inbox_events (status);
