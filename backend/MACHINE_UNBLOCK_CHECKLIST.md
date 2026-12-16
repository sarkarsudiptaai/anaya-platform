# Machine unblock checklist — Babi's PC (written 2026-12-12)

One page for the two checks that gate the 17 queued exit checks (only Identity
is green on this machine so far). Work top to bottom; paste back the output of
whichever step stops you. Nothing here deletes anything.

Repo on this machine: `D:\Personal\Projects\Ananya-ERP\anaya-platform\backend`
SDKs installed: 8.0.428, 9.0.321, 10.0.303, 10.0.404. PostgreSQL 16 and 18 both
installed; `psql.exe` is not on PATH (run it from its `bin` folder or by full path).

## 1. SDK 8 build (never reported after the switch)

The MSB6006 `csc.exe` crash (0xC0000409, 2026-12-06) persisted single-threaded
and with `UseSharedCompilation=false`, pointing at the SDK 10.0.404 toolchain,
not the code. Local `global.json` was switched `latestMajor` → `latestFeature`
and `dotnet --version` then printed 8.0.428 — but the build itself was never run.

From the backend folder, one command first:

```powershell
dotnet --version
dotnet build src/Shared/Anaya.Shared.Kernel/Anaya.Shared.Kernel.csproj
```

- `dotnet --version` must print `8.0.428`. If it prints a 10.x version, the
  local `global.json` pin is not in effect in that folder — stop and report.
- If Kernel passes, the full solution, single-threaded:

```powershell
dotnet build Anaya.sln -m:1 --no-incremental
```

- If MSB6006 returns even on 8.0.428, paste the first failing project name —
  that changes the diagnosis from toolchain to code.

### Which global.json to commit

The template copy here deliberately stays `latestMajor` (BUILD_NOTES.md,
2026-11-20): a VS 2026-only machine with no 8.0.4xx SDK cannot resolve
`latestFeature` at all. Babi's own repo is the opposite case — SDK 8.0.428 is
installed and SDK 10 crashes — so committing the `latestFeature` pin in
`anaya-platform` is correct for reproducibility there. The two files differing
is intentional, not drift.

## 2. PostgreSQL passwords, then the 16 databases

State on 2026-12-06: server answering on 5432, password authentication failed
for both `postgres` and `anaya`, so none of the 16 databases were created.
The trust-reset steps were sent that day; no outcome reported yet.

1. Which instance is actually running:

```powershell
Get-Service postgresql*
```

Note `postgresql-x64-16` vs `postgresql-x64-18` — every path below must match
the running one (examples use 18).

2. PowerShell as Administrator. In
   `C:\Program Files\PostgreSQL\18\data\pg_hba.conf`, change the two `host`
   lines for `127.0.0.1/32` and `::1/128` from `scram-sha-256` to `trust`, save.

3. Restart and inspect (no password needed under trust):

```powershell
Restart-Service postgresql-x64-18
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h localhost -p 5432 -U postgres -d postgres -c "SELECT rolname FROM pg_roles WHERE rolname = 'anaya'; SELECT datname FROM pg_database WHERE datname LIKE 'anaya%';"
```

4. Set passwords (use the password your connection strings expect; never paste
   it into chat). `ALTER ROLE postgres PASSWORD '...';` and either
   `ALTER ROLE anaya WITH PASSWORD '...';` if the role exists, or
   `CREATE ROLE anaya LOGIN PASSWORD '...';` if it does not.

5. Put `pg_hba.conf` back to `scram-sha-256` on both lines, save, restart the
   service again. Do not leave `trust` in place.

6. Verify as `anaya`, then create any missing databases. This loop skips
   existing ones, so `anaya_identity` (already proven) is safe:

```powershell
$dbs = 'anaya_identity','anaya_catalog','anaya_pricing','anaya_procurement','anaya_production','anaya_inventory','anaya_warehouse','anaya_pos','anaya_orders','anaya_returns','anaya_customer','anaya_finance','anaya_gst','anaya_planning','anaya_exceptions','anaya_integration'
foreach ($db in $dbs) {
  $exists = & "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h localhost -p 5432 -U postgres -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname = '$db'"
  if ($exists -ne '1') {
    & "C:\Program Files\PostgreSQL\18\bin\psql.exe" -h localhost -p 5432 -U postgres -d postgres -c "CREATE DATABASE $db OWNER anaya;"
  } else { Write-Host "$db already exists, skipped" }
}
```

Reporting (5016) is MongoDB (`anaya_reporting`) — correctly absent from the list.

## 3. What green unlocks

Both checks green → run the exit checks in port order from the files in this
folder: Catalog v2, Pricing, Procurement, Production, Inventory, Warehouse,
POS, Orders, Returns, Customer, Finance, GST, Planning, Exceptions, Reporting,
Integration, Gateway. Identity is already green and does not need re-running
unless the SDK or database instance changed underneath it — if the running
Postgres turns out to be 16 while Identity was proven against 18 (or the
reverse), say so before running the rest.
