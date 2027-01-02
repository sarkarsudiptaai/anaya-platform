# Provisioning — Admin web-driven (2027-01-02)

Rule: no manual command/env/file/script for shop setup. Anything else is a gap.

## What signup now seeds
`POST /identity/api/tenants` (anonymous signup) creates in one transaction:
tenant (TRIAL) + organisation + full permission catalogue + standard roles +
OWNER admin (email only) + **first store `MAIN`** + **till `TILL-1`** +
admin→store assignment. Rename store/till in Administration → Shop structure.

## POS store/till source
Web POS/stock/orders/devices read live Identity stores/registers created in
Admin (`LiveStoreDirectory`). `config/stores.json` serves explicit demo
opt-in (`ANAYA_DEMO=1`) only. Store/register **reads** need any authenticated
user; writes need `identity.stores.manage`.

## Tenant lifecycle (Admin → Shop structure → Tenant provisioning)
- `POST /identity/api/tenants/me/activate|suspend` (`identity.tenants.manage`)
- `POST /identity/api/tenants/me/sync-permissions` — idempotent catalogue
  sync for existing tenants; OWNER gains new codes, no re-seed script.
- `GET /identity/api/tenants/me/provisioning-status`

## Invite / login — honest placeholder
Invite email + Keycloak user creation are **NOT_CONFIGURED** until an
email/Keycloak-admin provider is frozen (vendor freeze rule). Today the
admin user links by email match on first OAuth login; no password is stored.
Next slice: Keycloak Admin API adapter behind config (realm, client,
service-account secret in vault) + invite email adapter, both NOT_CONFIGURED
by default, status shown in Admin.

## UoM / tax defaults — seeded (2027-01-02 rescan fix)
Catalog consumes `IdentityTenantCreated`
(`catalog.identity-tenant-created` queue) and idempotently seeds UoMs
PCS/KG/LTR + GST slabs GST-0/5/12/18/28 (CGST/SGST split, IGST full;
defaults, not tax advice) with outbox events for pack propagation.
Redelivery is a no-op (code-exists checks). Tenants created before the
consumer backfill via `POST /catalog/api/tenant-defaults/seed`
(`catalog.write`). Signup response + provisioning-status list these in
`seededDefaults` and state `inviteDelivery: NOT_CONFIGURED` honestly.

## Compose boot + secrets (2027-01-02 rescan fix)
`backend/docker/docker-compose.yml`: build contexts fixed to backend root
(Dockerfiles `COPY src/`), first boot creates all 16 PostgreSQL databases
and applies `backend/sql/*.sql` (init scripts, recorded in
`public.schema_version`); Reporting stays MongoDB. Boot:
`cp .env.example .env && docker compose up --build`. No passwords in
compose or base `appsettings.json` (empty placeholders; set
`ConnectionStrings__<Service>`/`RabbitMQ__Password`/`Jwt__SigningKey` from
environment) — dev-only values live in `docker/.env.example` and
`appsettings.Development.json`, so the native local run is unchanged.
Still open: migration runner for existing volumes, backup/restore,
TLS/HSTS + per-service signing keys (shared HS256 today).

## Schema version / migration runner
`backend/sql/00_schema_version.sql` creates `public.schema_version`
(idempotent). Runner design (next slice, one command in CI/deploy, never
per-shop): for each DB, apply numbered SQL files in order inside a
transaction, record file+SHA256, skip recorded, fail on checksum drift.
Until then SQL appends remain a deploy-step gap — tracked in gap register.
