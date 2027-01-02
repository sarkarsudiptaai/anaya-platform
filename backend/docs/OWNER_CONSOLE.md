# Owner console + invites + manual billing (2027-01-02 GTM slice)

Backend only in this slice; Admin UI screens are a follow-up. All paths via
Gateway (`/identity/...`) or direct Identity (`:5001`).

## Platform-owner permission — read first

Owner-console endpoints require the `platform.owner` permission. It is
**deliberately not in the tenant permission catalog** (`PermissionCatalog.All`,
97 codes): the catalog is seeded into every tenant and tenant OWNER gets all
of it, so cataloguing `platform.owner` would let any shop owner suspend or
bill every other tenant. Signup and `sync-permissions` never create it.

Grant it only inside a dedicated platform-operator tenant (create one tenant
for Anaya-the-operator, e.g. code `ANAYA-OPS`, sign its admin in once so the
user exists, then run against `anaya_identity`):

```sql
SET search_path TO identity;
-- permission row in the operator tenant
INSERT INTO permissions (id, tenant_id, code, name, module, created_at, updated_at, version)
SELECT gen_random_uuid(), t.id, 'platform.owner', 'Platform Owner', 'Platform', now(), now(), 1
FROM tenants t WHERE t.code = 'ANAYA-OPS'
ON CONFLICT (code) DO NOTHING;  -- permissions.code is globally UNIQUE in 01_identity.sql
-- link it to that tenant's OWNER role
INSERT INTO role_permissions (id, tenant_id, role_id, permission_id, created_at)
SELECT gen_random_uuid(), t.id, r.id, p.id, now()
FROM tenants t
JOIN roles r ON r.tenant_id = t.id AND r.code = 'OWNER'
JOIN permissions p ON p.tenant_id = t.id AND p.code = 'platform.owner'
WHERE t.code = 'ANAYA-OPS'
ON CONFLICT (role_id, permission_id) DO NOTHING;
```

Then sign out/in so the JWT carries `perm: platform.owner`. (Checked
against `sql/01_identity.sql` DDL 2027-01-02; not yet run on a live DB.)

## Owner console API (`platform.owner`)

| Method | Path | What |
|---|---|---|
| GET | `/identity/api/owner/tenants?page&pageSize&status&search` | All tenants + user/store/open-invoice counts |
| GET | `/identity/api/owner/tenants/{id}` | Tenant detail (plan, trial, billing) |
| POST | `/identity/api/owner/tenants/{id}/activate` | Activate any tenant |
| POST | `/identity/api/owner/tenants/{id}/suspend` | Suspend any tenant |
| PUT | `/identity/api/owner/tenants/{id}/plan` | `{planCode, trialEndsAt, billingStatus}` — billingStatus ∈ TRIAL/ACTIVE/PAST_DUE/CANCELLED |
| GET | `/identity/api/owner/billing/invoices?tenantId&status` | Manual invoices |
| POST | `/identity/api/owner/billing/invoices` | Create (issueNow default true) |
| POST | `/identity/api/owner/billing/invoices/{id}/issue` | DRAFT → ISSUED |
| POST | `/identity/api/owner/billing/invoices/{id}/mark-paid` | `{paymentReference}` — money received outside platform; flips tenant billing PAST_DUE/TRIAL → ACTIVE |
| POST | `/identity/api/owner/billing/invoices/{id}/void` | Void (not when PAID) |

Billing is **manual record-keeping only — no payment vendor, no checkout,
no GST e-invoice**. Invoice numbers are owner-supplied and globally unique.

Schema: `sql/17_identity_owner_console.sql` (idempotent; tenants plan/trial/
billing columns + `tenant_billing_invoices` + `user_invites`), applied by
`tools/migrate` or docker first-boot init.

## Invites (`identity.users.manage` to create; accept anonymous)

| Method | Path | What |
|---|---|---|
| GET | `/identity/api/invites/status` | Honest delivery state (NOT_CONFIGURED) |
| POST | `/identity/api/invites` | `{email, fullName, roleIds, validDays}` → returns raw token **once** |
| GET | `/identity/api/invites` | Own-tenant invites (hash never exposed) |
| POST | `/identity/api/invites/{id}/revoke` | Revoke pending invite |
| POST | `/identity/api/invites/accept` | `{token, email}` anonymous, rate-limited at Gateway |

Flow today (dev/manual): admin creates invite → shares the one-time token by
hand → invitee accepts with token + invited email → local user created/
activated with invited roles → sign-in by OAuth email-match (no password
stored). Only the token's SHA-256 hash is stored; re-inviting the same email
revokes the prior pending invite; accept is single-use and expiry-checked;
an email belonging to another tenant conflicts.

Delivery stays behind `IInviteDeliveryAdapter`
(`NotConfiguredInviteDeliveryAdapter` registered): email sending and
Keycloak-admin user creation are **NOT_CONFIGURED** until a provider is
frozen. Reserved config (values alone enable nothing):
`Invite:Provider`, `Invite:FromAddress`, `Invite:KeycloakAdminBaseUrl`,
`Invite:KeycloakRealm`, `Invite:KeycloakClientId`,
`Invite:KeycloakClientSecret` (vault/env only, never commit).
