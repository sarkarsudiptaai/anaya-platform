# Anaya restore (2027-01-02 GTM slice) — PowerShell twin of restore.sh.
# DESTRUCTIVE. Guarded: -ConfirmRestore switch + refuses while any Anaya
# service port 5000-5017 answers. Usage:
#   .\tools\backup\restore.ps1 .\backups\<timestamp> -ConfirmRestore
param([Parameter(Mandatory)][string]$BackupDir, [switch]$ConfirmRestore)
$ErrorActionPreference = "Stop"
if (-not $ConfirmRestore) {
  throw "Refusing: re-run with -ConfirmRestore after reading docs/BACKUP_RESTORE.md"
}
foreach ($port in 5000..5017) {
  $busy = Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue
  if ($busy) { throw "Refusing: something is listening on port $port - stop all Anaya services first." }
}
$env:PGHOST = if ($env:PGHOST) { $env:PGHOST } else { "localhost" }
$env:PGPORT = if ($env:PGPORT) { $env:PGPORT } else { "5432" }
$env:PGUSER = if ($env:PGUSER) { $env:PGUSER } else { "anaya" }
$Psql = if ($env:PG_BIN) { Join-Path $env:PG_BIN "psql.exe" } else { "psql" }
$PgRestore = if ($env:PG_BIN) { Join-Path $env:PG_BIN "pg_restore.exe" } else { "pg_restore" }
$MongoRestore = if ($env:MONGO_BIN) { Join-Path $env:MONGO_BIN "mongorestore.exe" } else { "mongorestore" }

$sums = Join-Path $BackupDir "SHA256SUMS"
if (Test-Path $sums) {
  foreach ($line in Get-Content $sums) {
    if ($line -match "^([0-9a-f]{64})\s+\*?(.+)$") {
      $actual = (Get-FileHash (Join-Path $BackupDir $Matches[2].Trim()) -Algorithm SHA256).Hash.ToLower()
      if ($actual -ne $Matches[1]) { throw "checksum mismatch: $($Matches[2])" }
    }
  }
}
foreach ($dump in Get-ChildItem (Join-Path $BackupDir "anaya_*.dump")) {
  $db = $dump.BaseName
  Write-Host "restore $db"
  & $Psql -d postgres -v ON_ERROR_STOP=1 -c "DROP DATABASE IF EXISTS $db WITH (FORCE)" | Out-Null
  & $Psql -d postgres -v ON_ERROR_STOP=1 -c "CREATE DATABASE $db" | Out-Null
  & $PgRestore -d $db --no-owner $dump.FullName
  if ($LASTEXITCODE -ne 0) { throw "pg_restore failed: $db" }
}
$mongo = Join-Path $BackupDir "mongo"
if (Test-Path $mongo) {
  if (-not (Get-Command $MongoRestore -ErrorAction SilentlyContinue)) {
    throw "mongorestore missing - Mongo NOT restored"
  }
  $uri = if ($env:MONGO_URI) { $env:MONGO_URI } else { "mongodb://localhost:27017" }
  & $MongoRestore --uri=$uri --drop $mongo
  if ($LASTEXITCODE -ne 0) { throw "mongorestore failed" }
}
Write-Host "restore complete. Run tools\migrate\migrate.ps1 for newer schema appends, then start services."
