# Anaya — run everything locally (Babi's PC)

Written 2026-12-12. Repo layout on this machine:
`D:\Personal\Projects\Ananya-ERP\anaya-platform\` with `backend\`, `frontend\`, `db\`.
Work top to bottom. The two machine blockers (SDK 8 build, PostgreSQL password)
are covered step-by-step in `backend\MACHINE_UNBLOCK_CHECKLIST.md`.

## 0. Prerequisites

- .NET SDK 8.0.428 selected by `backend\global.json` (`rollForward: latestFeature`).
  SDK 10.0.404 crashes the compiler (MSB6006) — do not build with it.
- PostgreSQL 16 or 18 running on `localhost:5432` (either is fine; 13+ required).
- Node.js for the frontend.
- Docker Desktop only if you use compose for infrastructure (step 4) — recommended.

## 1. PostgreSQL login (the current blocker)

Password authentication currently fails for both `postgres` and `anaya`.
Finish the `pg_hba.conf` trust reset in the checklist §2, then set the
passwords. The rule that matters: **the `anaya` role's password must equal
the password already in every service's `appsettings.json`** — or update all
16 appsettings files to the password you set. Host/port/user need no change:
every connection string already says `Host=localhost;Port=5432;Username=anaya`.

One-time, as `postgres`, so the master script can create databases as `anaya`:

```sql
ALTER ROLE anaya CREATEDB;
```

## 2. Databases — one script creates all 16 and runs every schema

Yes, one script does it all: `db\create-all-databases.sql`. From the `db\` folder:

```powershell
psql -h localhost -p 5432 -U anaya -d postgres -f create-all-databases.sql
```

(`psql.exe` is not on PATH — run it from `C:\Program Files\PostgreSQL\18\bin\`
or by full path.)

It creates each database if missing, then switches into it and runs its
schema file, one after another:

| Database | Schema file |
|---|---|
| anaya_identity | sql/01_identity.sql + sql/01b_identity_auth.sql |
| anaya_catalog | sql/02_catalog.sql |
| anaya_pricing | sql/03_pricing.sql |
| anaya_procurement | sql/04_procurement.sql |
| anaya_production | sql/05_production.sql |
| anaya_inventory | sql/06_inventory.sql |
| anaya_warehouse | sql/07_warehouse.sql |
| anaya_pos | sql/08_pos.sql |
| anaya_orders | sql/09_orders.sql |
| anaya_returns | sql/10_returns.sql |
| anaya_customer | sql/11_customer.sql |
| anaya_finance | sql/12_finance.sql |
| anaya_gst | sql/13_gst.sql |
| anaya_planning | sql/14_planning.sql |
| anaya_exceptions | sql/15_exceptions.sql |
| anaya_integration | sql/16_integration.sql |

Reporting (5016) has no SQL database — it is MongoDB (`anaya_reporting`).
The Gateway (5000) has no database.

**Warning:** the schema files are not idempotent (`CREATE TABLE` without
`IF NOT EXISTS`). Run the script against fresh/empty databases. If
`anaya_identity` already has its schema from your earlier run, comment out
the two identity `\i` lines in the script first — otherwise it stops there
(`ON_ERROR_STOP` is on so failures are loud, not silent).

Verify afterwards by counting tables per database
(`SELECT count(*) FROM information_schema.tables WHERE table_schema NOT IN
('pg_catalog','information_schema');`). Expected: identity **16**
(14 from `01` + `user_identities` and `refresh_tokens` from `01b`),
catalog 11, pricing 9, procurement 10, production 14, inventory 11,
warehouse 10, pos 9, orders 10, returns 7, customer 7, finance 11, gst 8,
planning 8, exceptions 8, integration 8 — **157 total**.
Note: `db\RUN_AND_VERIFY.md` was corrected 2026-12-13 to these numbers
(its §2 previously omitted `01b_identity_auth.sql` and §3 said identity
14 / total 155). If your copy still says 14 / 155, it is the old one —
16 / 157 is correct; do not re-run anything to chase 14.

## 3. Config changes — the complete list

1. **`backend\global.json`** — `latestFeature` (already done locally; commit it
   to this repo so a fresh clone keeps SDK 8). The template copy deliberately
   stays `latestMajor` — do not change that one.
2. **Database password** — as step 1. Nothing else in the connection strings.
3. **Identity OAuth** — `OAuth:Provider/Authority/ClientId/ClientSecret` in
   Identity's `appsettings.json` are currently empty. Create the Keycloak
   realm `anaya` and confidential client `anaya-web` per
   `backend\KEYCLOAK_SETUP.md`, then set the four values (secret via
   environment variable, never committed):
   `keycloak`, `http://localhost:8080/realms/anaya`, `anaya-web`, secret.
4. **RabbitMQ credentials** — service appsettings say `guest` on localhost;
   the compose RabbitMQ creates user `anaya` instead (guest disabled). Align
   one side: either set `RabbitMQ:Username/Password` in the services to the
   compose user, or run RabbitMQ with guest enabled.
5. **Frontend env** — copy `frontend\anaya-web\.env.local.example` to
   `.env.local`. No edits: the defaults already point at gateway
   `http://localhost:5000`, Keycloak `http://localhost:8080/realms/anaya`,
   app `http://localhost:3000`.
6. **Store config** — `frontend\anaya-web\config\stores.json` already carries
   the Main Road store and Till 1/Till 2 IDs. No change.

## 4. Infrastructure (RabbitMQ, Redis, Keycloak, MongoDB)

From `backend\docker\`, start only the infrastructure containers and keep
PostgreSQL + the services on the host (this matches your current setup and
keeps Keycloak login working, since browser and Identity both reach
`http://localhost:8080`):

```powershell
docker compose up -d rabbitmq redis keycloak mongodb
```

Full `docker compose up` also works, but then stop your local PostgreSQL
service first (compose postgres also wants host port 5432), the schema is
still yours to run (compose never runs it), and Identity-in-compose needs
the extra host mapping in `KEYCLOAK_SETUP.md` for login.

## 5. Backend

From `backend\`:

```powershell
dotnet --version        # must print 8.0.428
dotnet build Anaya.sln -m:1 --no-incremental
```

Then run services. For exit checks, run one service at a time as each
`*_EXIT_CHECK.md` says. For the full stack, run each API in its own terminal:

```powershell
dotnet run --project src\Services\Identity\Anaya.Identity.Api
dotnet run --project src\Services\Catalog\Anaya.Catalog.Api
# ... Pricing 5003, Procurement 5004, Production 5005, Inventory 5006,
# Warehouse 5007, POS 5008, Orders 5009, Returns 5010, Customer 5011,
# Finance 5012, GST 5013, Planning 5014, Exceptions 5015,
# Reporting 5016, Integration 5017
dotnet run --project src\Services\Gateway\Anaya.Gateway
```

Ports: Gateway 5000, Identity 5001, Catalog 5002, then 5003–5017 in the
order above. Each service answers `GET http://localhost:<port>/health`.
The frontend talks only to the Gateway (5000). Gateway routing: base
`appsettings.json` cluster destinations are docker-compose DNS names
(`identity-api:5001`, …); `appsettings.Development.json` overrides all 17
to `localhost:5001–5017` for this native run, and compose overrides them
back to DNS via `ReverseProxy__Clusters__…` env vars. No manual env
override is needed natively — if sign-in fails with "token exchange",
the Gateway is running an old build/config; pull and restart it.

## 6. Frontend

```powershell
cd frontend\anaya-web
npm install
npm run dev
```

Open `http://localhost:3000`. Screens are live-first: with the backend down
they show labelled demo data, so a demo badge means that screen could not
reach its service.

## 7. First login

No auto-provisioning: the login email must exist as a user in Identity
(JIT linking by email) and as a user in Keycloak realm `anaya`.
`backend\IDENTITY_EXIT_CHECK.md` walks through creating the tenant and user;
that check is already green on this machine, so your existing tenant/user
from that run should still work once the databases and Keycloak are up —
provided the running PostgreSQL instance is the same one Identity was
proven against.

## 8. Verify

Run the 17 queued exit checks in the order in the checklist §3 (Catalog v2
first). Only Identity is green so far. Live proof of the frontend day loop
is `frontend\anaya-web\FRONTEND_EXIT_CHECK.md` Steps 4–5.
