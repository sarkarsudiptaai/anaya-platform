-- ============================================================
-- Anaya Platform — Identity Service, auth delta
-- Database: anaya_identity (run AFTER sql/01_identity.sql)
-- Source: SERVICE_BLUEPRINT.md (framework guidelines v2, 2026-11-21)
-- Ginesys: Unknown — to verify
-- PostgreSQL 16. DDL only — no seed data.
--
-- Why this file exists: 01_identity.sql has the organisation spine
-- (tenants, users, roles, permissions) but authentication is delegated
-- to an external OAuth 2.0 / OpenID Connect provider, so the platform
-- stores NO passwords and no password hashes at all. What it must
-- remember is which external identity belongs to which local user
-- (user_identities), plus its own refresh tokens. It also fixes
-- permissions.code, whose global UNIQUE makes per-tenant permission
-- rows impossible (the same code could never exist for two tenants).
-- ============================================================

SET search_path TO identity;

-- ------------------------------------------------------------
-- user_identities
-- ------------------------------------------------------------
-- Links a local user to one identity at an external OAuth provider.
-- The provider's subject is the stable key (emails can change at the
-- provider); a user may link more than one provider over time.
CREATE TABLE IF NOT EXISTS user_identities (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    user_id     uuid NOT NULL REFERENCES users (id),
    provider    text NOT NULL,
    subject     text NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT now(),
    UNIQUE (provider, subject),
    UNIQUE (user_id, provider)
);
COMMENT ON TABLE user_identities IS 'Which external OAuth identity belongs to which local user; the provider subject is the stable key, emails can change.';
CREATE INDEX IF NOT EXISTS idx_user_identities_tenant_id ON user_identities (tenant_id);
CREATE INDEX IF NOT EXISTS idx_user_identities_user_id ON user_identities (user_id);

-- ------------------------------------------------------------
-- refresh_tokens
-- ------------------------------------------------------------
-- Opaque refresh tokens for the platform JWTs this service mints.
-- Only the SHA-256 hash of the token is stored; the raw token is shown
-- to the caller once, at issue time. Rotation: a refresh marks the old
-- row revoked and points it at the new row (replaced_by_token_id);
-- presenting an already-rotated token means possible theft and revokes
-- every token for that user.
CREATE TABLE IF NOT EXISTS refresh_tokens (
    id                   uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id            uuid NOT NULL,
    user_id              uuid NOT NULL REFERENCES users (id),
    token_hash           text NOT NULL UNIQUE,
    expires_at           timestamptz NOT NULL,
    revoked_at           timestamptz,
    replaced_by_token_id uuid REFERENCES refresh_tokens (id),
    created_at           timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE refresh_tokens IS 'Refresh tokens for the custom JWT auth; only token hashes are stored, never raw tokens.';
CREATE INDEX IF NOT EXISTS idx_refresh_tokens_tenant_id ON refresh_tokens (tenant_id);
CREATE INDEX IF NOT EXISTS idx_refresh_tokens_user_id ON refresh_tokens (user_id);

-- ------------------------------------------------------------
-- permissions.code: global UNIQUE -> per-tenant UNIQUE
-- ------------------------------------------------------------
-- 01_identity.sql declared `code text NOT NULL UNIQUE`, which allows a
-- code to exist for one tenant only. Permissions are per-tenant rows
-- (each tenant seeds its own set from the platform catalog), so the
-- uniqueness must be scoped to the tenant, like roles.code already is.
ALTER TABLE permissions DROP CONSTRAINT IF EXISTS permissions_code_key;
ALTER TABLE permissions DROP CONSTRAINT IF EXISTS uq_permissions_tenant_code;
ALTER TABLE permissions ADD CONSTRAINT uq_permissions_tenant_code UNIQUE (tenant_id, code);
