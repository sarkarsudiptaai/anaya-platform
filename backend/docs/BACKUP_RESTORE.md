# Backup / restore runbook (2027-01-02 GTM slice)

Scripts: `tools/backup/backup.sh|ps1`, `tools/backup/restore.sh|ps1`.
No secrets in scripts — connection via env (`PGHOST/PGPORT/PGUSER/
PGPASSWORD`, `MONGO_URI`); on Windows set `PG_BIN`/`MONGO_BIN` if the
tools are not on PATH (psql is not on PATH on Babi's machine).

## What a backup contains

- `pg_dump -Fc` of all **16 PostgreSQL databases** (identity … integration)
- `mongodump` of MongoDB (Reporting) — skipped with a loud warning if
  `mongodump` is missing; a backup without it is **not** complete
- `manifest.txt`: timestamp, database list, per-DB `schema_version` rows,
  and the config **key names** to re-supply from vault/env (values never
  in the backup)
- `SHA256SUMS` over the dumps (verified by restore)

Not included: Redis (cache, rebuildable), RabbitMQ queues (in-flight
outbox rows live in PostgreSQL and republish), Keycloak realm (export
separately when identity moves to Keycloak-admin), uploaded files/object
storage (none yet), TLS certs/secrets (vault).

## Backup

```bash
export PGPASSWORD=...            # or ~/.pgpass
bash tools/backup/backup.sh      # -> ./backups/<timestamp>/
```
```powershell
$env:PGPASSWORD = "..."; $env:PG_BIN = "C:\Program Files\PostgreSQL\16\bin"
.\tools\backup\backup.ps1
```

Schedule daily (Task Scheduler / cron) and copy off-machine; a backup on
the same disk as the database is a convenience, not disaster recovery.
Keep at least 7 daily + 4 weekly. **Test-restore monthly** into a scratch
instance — an untested backup is a hope.

## Restore (destructive — read all)

Guards built in: restore refuses without explicit confirmation
(`ANAYA_RESTORE_CONFIRM=YES` / `-ConfirmRestore`) and refuses while
anything listens on ports 5000–5017 (services must be stopped first).
It verifies SHA256SUMS, then per database: drop → create → `pg_restore
--no-owner`; Mongo via `mongorestore --drop`.

```bash
# 1. stop all Anaya services + Gateway
ANAYA_RESTORE_CONFIRM=YES bash tools/backup/restore.sh ./backups/<timestamp>
# 2. apply any schema appends newer than the backup
bash tools/migrate/migrate.sh
# 3. re-supply secrets from vault/env, start services, check
curl http://localhost:5000/health/aggregate   # with a staff JWT for detail
```

## Recovery objectives (honest, current state)

- RPO: last backup (daily schedule ⇒ up to 24 h of data loss). PITR/WAL
  archiving is **not** set up — next ops slice if a paying tenant needs it.
- RTO: dump restore of 16 small DBs is minutes; dominated by reinstalling
  infra (Postgres/Mongo/Redis/Rabbit/Keycloak) on a fresh machine.
- Rollback of a bad deploy = restore pre-deploy backup + previous build;
  schema appends are additive/idempotent by rule so old code tolerates
  new columns/tables.
