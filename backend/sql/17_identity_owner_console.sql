-- ============================================================
-- Anaya Platform — Identity owner console + invites (2027-01-02 GTM slice)
-- Database: anaya_identity ONLY. Idempotent append: safe to re-run.
-- Apply via tools/migrate (records public.schema_version) or psql manually.
-- Manual billing only — no payment vendor. Invite delivery NOT_CONFIGURED
-- until an email/Keycloak-admin provider is frozen.
-- ============================================================

CREATE SCHEMA IF NOT EXISTS identity;
SET search_path TO identity;

-- Plan / trial / billing fields on tenants.
ALTER TABLE identity.tenants ADD COLUMN IF NOT EXISTS plan_code text NOT NULL DEFAULT 'TRIAL';
ALTER TABLE identity.tenants ADD COLUMN IF NOT EXISTS trial_ends_at timestamptz;
ALTER TABLE identity.tenants ADD COLUMN IF NOT EXISTS billing_status text NOT NULL DEFAULT 'TRIAL';

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'CK_Tenants_BillingStatus') THEN
        ALTER TABLE identity.tenants ADD CONSTRAINT "CK_Tenants_BillingStatus"
            CHECK (billing_status IN ('TRIAL', 'ACTIVE', 'PAST_DUE', 'CANCELLED'));
    END IF;
END $$;

-- Manual platform billing invoices (owner console). tenant_id = billed
-- tenant; no FK across the platform boundary by design (same rule as other
-- services: ids are references, integrity enforced in the application).
CREATE TABLE IF NOT EXISTS identity.tenant_billing_invoices (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id         uuid NOT NULL,
    invoice_number    text NOT NULL UNIQUE,
    plan_code         text NOT NULL,
    period_start      date NOT NULL,
    period_end        date NOT NULL,
    amount            numeric(14,2) NOT NULL CHECK (amount >= 0),
    currency          text NOT NULL DEFAULT 'INR',
    status            text NOT NULL DEFAULT 'DRAFT'
                      CHECK (status IN ('DRAFT', 'ISSUED', 'PAID', 'VOID')),
    issued_at         timestamptz,
    paid_at           timestamptz,
    payment_reference text,
    notes             text,
    created_at        timestamptz NOT NULL DEFAULT now(),
    updated_at        timestamptz NOT NULL DEFAULT now(),
    created_by        uuid,
    updated_by        uuid,
    version           integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_tenant_billing_invoices_tenant_status
    ON identity.tenant_billing_invoices (tenant_id, status);

-- Team invites: only the SHA-256 token hash is stored, never the raw token.
CREATE TABLE IF NOT EXISTS identity.user_invites (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    email           text NOT NULL,
    full_name       text,
    role_ids_csv    text NOT NULL DEFAULT '',
    token_hash      text NOT NULL UNIQUE,
    status          text NOT NULL DEFAULT 'PENDING'
                    CHECK (status IN ('PENDING', 'ACCEPTED', 'REVOKED', 'EXPIRED')),
    expires_at      timestamptz NOT NULL,
    accepted_at     timestamptz,
    accepted_user_id uuid,
    delivery_status text NOT NULL DEFAULT 'NOT_CONFIGURED',
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_user_invites_tenant_email_status
    ON identity.user_invites (tenant_id, email, status);

-- Schema-version record (table created by 00_schema_version.sql; create
-- defensively so this append also works standalone on an existing volume).
CREATE TABLE IF NOT EXISTS public.schema_version (
    file_name   text PRIMARY KEY,
    applied_at  timestamptz NOT NULL DEFAULT now(),
    checksum    text
);
INSERT INTO public.schema_version (file_name)
VALUES ('17_identity_owner_console.sql')
ON CONFLICT (file_name) DO NOTHING;
