# Anaya schema migration runner (2027-01-02 GTM slice) — PowerShell twin of
# migrate.sh. Applies backend/sql files per database IN MANIFEST ORDER,
# records each in public.schema_version with SHA-256, skips recorded files,
# FAILS on checksum drift. Safe to re-run.
#
# Usage (from backend folder):
#   $env:PGPASSWORD = "..."   # never hard-code; or use .pgpass
#   .\tools\migrate\migrate.ps1 [-DryRun] [-Only anaya_identity]
# Env: PGHOST (localhost) PGPORT (5432) PGUSER (anaya) PGPASSWORD,
#      ANAYA_SQL_DIR (default ..\..\sql relative to this script),
#      PSQL (path to psql.exe if not on PATH — Babi's machine: psql is not
#      on PATH, set e.g. $env:PSQL = "C:\Program Files\PostgreSQL\16\bin\psql.exe")
param([switch]$DryRun, [string]$Only = "")
$ErrorActionPreference = "Stop"

$SqlDir = if ($env:ANAYA_SQL_DIR) { $env:ANAYA_SQL_DIR } else { Join-Path $PSScriptRoot "..\..\sql" }
$env:PGHOST = if ($env:PGHOST) { $env:PGHOST } else { "localhost" }
$env:PGPORT = if ($env:PGPORT) { $env:PGPORT } else { "5432" }
$env:PGUSER = if ($env:PGUSER) { $env:PGUSER } else { "anaya" }
$Psql = if ($env:PSQL) { $env:PSQL } else { "psql" }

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

function Invoke-Psql([string]$Db, [string[]]$Args) {
  $out = & $Psql -v ON_ERROR_STOP=1 -d $Db -t -A @Args
  if ($LASTEXITCODE -ne 0) { throw "psql failed ($Db): $Args" }
  return ($out | Out-String).Trim()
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
    Write-Host "  apply $file"
    & $Psql -v ON_ERROR_STOP=1 -d $db --single-transaction -f $path `
      -c "INSERT INTO public.schema_version (file_name, checksum) VALUES ('$file','$sum') ON CONFLICT (file_name) DO UPDATE SET checksum=EXCLUDED.checksum, applied_at=now()" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "apply failed: $db $file" }
  }
}
Write-Host "migrate: done (dry-run=$DryRun)"
