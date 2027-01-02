# Schema migration runner

One command applies every `backend/sql/*.sql` file to its database, in
manifest order, recording file + SHA-256 in `public.schema_version` per
database. Recorded files are skipped; a recorded file whose content
changed **fails the run** (checksum drift) — ship a new append instead of
editing an applied file. Safe to re-run; creates missing databases.

```bash
export PGPASSWORD=...                 # or ~/.pgpass; never in scripts
bash tools/migrate/migrate.sh --dry-run        # show plan, touch nothing
bash tools/migrate/migrate.sh                  # apply all 16 DBs
bash tools/migrate/migrate.sh --only anaya_identity
```
```powershell
$env:PGPASSWORD = "..."
$env:PSQL = "C:\Program Files\PostgreSQL\19\bin\psql.exe"  # not on PATH locally
.\tools\migrate\migrate.ps1 -DryRun
.\tools\migrate\migrate.ps1
```

Env: `PGHOST` (default `127.0.0.1` — not `localhost`, which can resolve
to IPv6 `::1` first on Windows and hang), `PGPORT` (5432), `PGUSER`
(anaya), `PGPASSWORD` (required; psql runs with `-w` and never prompts,
so a missing/wrong password fails fast instead of hanging),
`ANAYA_SQL_DIR` (default `../../sql` from the script).

## Rules for new schema changes

1. Additive, idempotent DDL only (`ADD COLUMN IF NOT EXISTS`,
   `CREATE TABLE/INDEX IF NOT EXISTS`, guarded constraints) in a new
   `sql/<nn>_<service>_<slug>.sql` — never edit an applied file.
2. Add the file to the manifest in **both** `migrate.sh` and
   `migrate.ps1` (and docker init script if first-boot needs it).
3. End the file by recording itself in `public.schema_version`
   (see `17_identity_owner_console.sql`) so manual psql runs also register.
4. Run `--dry-run`, then apply, then re-run to prove idempotence.

Reporting has no SQL (MongoDB). Existing volumes created before this
runner: files already applied by docker init are recorded without
checksums; the runner accepts them (skip) — drift detection starts from
the first runner-applied file. To backfill checksums, delete the
`schema_version` row only if you are certain the file was applied as-is;
the idempotent DDL will simply re-apply.

## Existing databases (baseline adoption)

Databases created before this runner (e.g. Babi's local stack, where
`01_identity.sql` failed with `relation "tenants" already exists`): every
SQL file's DDL is idempotent (`CREATE TABLE/INDEX IF NOT EXISTS`,
`ADD COLUMN IF NOT EXISTS`, constraint swaps drop-if-exists first, guarded
backfills). The runner detects existing tables and prints
`baseline-adopt <file>`: existing objects/data are untouched, only missing
append tables/columns/indexes are created, and the file is then recorded
with its checksum. Re-running prints `skip <file> (recorded)` for all.
