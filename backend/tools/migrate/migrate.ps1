# Anaya schema migration runner (2027-01-02 GTM slice) - PowerShell twin of
# migrate.sh. Applies backend/sql files per database IN MANIFEST ORDER,
# records each in public.schema_version with SHA-256, skips recorded files,
# FAILS on checksum drift. Safe to re-run.
# Existing databases (schema created before this runner): all SQL DDL is
# idempotent (CREATE TABLE/INDEX IF NOT EXISTS, ADD COLUMN IF NOT EXISTS,
# constraint swaps drop-if-exists first), so an unrecorded file on a
# populated DB is adopted as baseline - existing objects are left untouched,
# only missing appends (tables/columns/indexes) are created, then the file
# is recorded with its checksum. It never drops or recreates data.
#
# Usage (from backend folder):
#   $env:PGPASSWORD = "..."   # never hard-code; or use .pgpass
#   .\tools\migrate\migrate.ps1 [-DryRun] [-Only anaya_identity]
# Env: PGHOST (127.0.0.1 - NOT localhost: on Windows localhost can resolve
#      to IPv6 ::1 first and psql then hangs/prompts where 127.0.0.1 works)
#      PGPORT (5432) PGUSER (anaya) PGPASSWORD (required: psql runs with
#      -w, it never prompts - a missing/wrong password fails fast),
#      ANAYA_SQL_DIR (default ..\..\sql relative to this script),
#      PSQL (path to psql.exe if not on PATH - Babi's machine: psql is not
#      on PATH, set e.g. $env:PSQL = "C:\Program Files\PostgreSQL\19\bin\psql.exe")
param([switch]$DryRun, [string]$Only = "")
$ErrorActionPreference = "Stop"

$SqlDir = if ($env:ANAYA_SQL_DIR) { $env:ANAYA_SQL_DIR } else { Join-Path $PSScriptRoot "..\..\sql" }
$env:PGHOST = if ($env:PGHOST) { $env:PGHOST } else { "127.0.0.1" }
$env:PGPORT = if ($env:PGPORT) { $env:PGPORT } else { "5432" }
$env:PGUSER = if ($env:PGUSER) { $env:PGUSER } else { "anaya" }
# Fail fast instead of hanging on an unreachable host.
$env:PGCONNECT_TIMEOUT = if ($env:PGCONNECT_TIMEOUT) { $env:PGCONNECT_TIMEOUT } else { "5" }
$Psql = if ($env:PSQL) { $env:PSQL } else { "psql" }
if (-not $DryRun -and -not $env:PGPASSWORD) {
  throw "PGPASSWORD is not set. Run: `$env:PGPASSWORD = '<db password>' then re-run. (psql runs with -w and will not prompt.)"
}

# Manifest: keep in sync with migrate.sh.
$Manifest = [ordered]@{
  anaya_identity    = @("00_schema_version.sql","01_identity.sql","01b_identity_auth.sql","17_identity_owner_console.sql")
  anaya_catalog     = @("00_schema_version.sql","02_catalog.sql")
  anaya_pricing     = @("00_schema_version.sql","03_pricing.sql")
  anaya_procurement = @("00_schema_version.sql","04_procurement.sql")
  anaya_production  = @("00_schema_version.sql","05_production.sql")
  anaya_inventory   = @("00_schema_version.sql","06_inventory.sql")
  anaya_warehouse   = @("00_schema_version.sql","07_warehouse.sql")
  anaya_pos         = @("00_schema_version.sql","08_pos.sql")
  anaya_orders      = @("00_schema_version.sql","09_orders.sql")
  anaya_returns     = @("00_schema_version.sql","10_returns.sql")
  anaya_customer    = @("00_schema_version.sql","11_customer.sql")
  anaya_finance     = @("00_schema_version.sql","12_finance.sql")
  anaya_gst         = @("00_schema_version.sql","13_gst.sql")
  anaya_planning    = @("00_schema_version.sql","14_planning.sql")
  anaya_exceptions  = @("00_schema_version.sql","15_exceptions.sql")
  anaya_integration = @("00_schema_version.sql","16_integration.sql")
}

# NOTE: the parameter must NOT be named $Args - PowerShell's automatic
# $args variable shadows it, the -c/-f arguments silently vanish, and psql
# starts interactively waiting on stdin (the 2027-01-02 hang at
# "== anaya_identity"). -w = never prompt for a password; stdin is closed
# ($null |) so psql can never block reading the console.
function Invoke-Psql([string]$Db, [string[]]$PsqlArgs) {
  $out = $null | & $Psql -X -w -v ON_ERROR_STOP=1 -h $env:PGHOST -p $env:PGPORT -U $env:PGUSER -d $Db -t -A @PsqlArgs
  if ($LASTEXITCODE -ne 0) { throw ("psql failed ({0}): {1} - check PGPASSWORD/PGHOST ({2}:{3}) and that PostgreSQL is running" -f $Db, ($PsqlArgs -join ' '), $env:PGHOST, $env:PGPORT) }
  return ($out | Out-String).Trim()
}

if (-not $DryRun) {
  Write-Host "connecting to PostgreSQL at $($env:PGHOST):$($env:PGPORT) as $($env:PGUSER) ..."
  Invoke-Psql "postgres" @("-c", "SELECT 1") | Out-Null
  Write-Host "connected."
}

foreach ($db in $Manifest.Keys) {
  if ($Only -and $Only -ne $db) { continue }
  Write-Host "== $db"
  if (-not $DryRun) {
    $exists = Invoke-Psql "postgres" @("-c", "SELECT 1 FROM pg_database WHERE datname='$db'")
    if ($exists -ne "1") {
      Write-Host "  creating database $db"
      Invoke-Psql "postgres" @("-c", "CREATE DATABASE $db") | Out-Null
    }
    Invoke-Psql $db @("-f", (Join-Path $SqlDir "00_schema_version.sql")) | Out-Null
    $existingTables = Invoke-Psql $db @("-c", "SELECT count(*) FROM information_schema.tables WHERE table_schema NOT IN ('pg_catalog','information_schema') AND table_name <> 'schema_version'")
    if ([int]$existingTables -gt 0) { Write-Host "  existing schema detected ($existingTables tables) - unrecorded files will be baseline-adopted (idempotent DDL, appends only)" }
  }
  foreach ($file in $Manifest[$db]) {
    $path = Join-Path $SqlDir $file
    if (-not (Test-Path $path)) { throw "MISSING $file" }
    $sum = (Get-FileHash $path -Algorithm SHA256).Hash.ToLower()
    $recorded = "__ABSENT__"
    if (-not $DryRun) {
      $present = Invoke-Psql $db @("-c", "SELECT count(*) FROM public.schema_version WHERE file_name='$file'")
      if ($present -ne "0") {
        $recorded = Invoke-Psql $db @("-c", "SELECT COALESCE(checksum,'') FROM public.schema_version WHERE file_name='$file'")
      }
    }
    if ($recorded -ne "__ABSENT__") {
      if ($recorded -and $recorded -ne $sum) {
        throw "DRIFT $file recorded=$recorded current=$sum - refusing. Restore the file or ship a new append."
      }
      Write-Host "  skip $file (recorded)"; continue
    }
    if ($DryRun) { Write-Host "  would apply $file sha256=$sum"; continue }
    if ([int]$existingTables -gt 0) { Write-Host "  baseline-adopt $file (existing objects untouched, missing appends created)" } else { Write-Host "  apply $file" }
    $null | & $Psql -X -w -v ON_ERROR_STOP=1 -h $env:PGHOST -p $env:PGPORT -U $env:PGUSER -d $db --single-transaction -f $path `
      -c "INSERT INTO public.schema_version (file_name, checksum) VALUES ('$file','$sum') ON CONFLICT (file_name) DO UPDATE SET checksum=EXCLUDED.checksum, applied_at=now()" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "apply failed: $db $file" }
  }
}
Write-Host "migrate: done (dry-run=$DryRun)"
