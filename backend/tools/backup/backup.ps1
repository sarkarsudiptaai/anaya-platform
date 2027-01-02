# Anaya backup (2027-01-02 GTM slice) — PowerShell twin of backup.sh.
# pg_dump all 16 PostgreSQL DBs + Mongo dump + manifest (no secret values).
# Env: PGHOST PGPORT PGUSER PGPASSWORD MONGO_URI ANAYA_BACKUP_DIR,
#      PG_BIN (folder with pg_dump.exe/psql.exe if not on PATH),
#      MONGO_BIN (folder with mongodump.exe if not on PATH)
$ErrorActionPreference = "Stop"
$Dbs = @("anaya_identity","anaya_catalog","anaya_pricing","anaya_procurement","anaya_production","anaya_inventory","anaya_warehouse","anaya_pos","anaya_orders","anaya_returns","anaya_customer","anaya_finance","anaya_gst","anaya_planning","anaya_exceptions","anaya_integration")
$env:PGHOST = if ($env:PGHOST) { $env:PGHOST } else { "localhost" }
$env:PGPORT = if ($env:PGPORT) { $env:PGPORT } else { "5432" }
$env:PGUSER = if ($env:PGUSER) { $env:PGUSER } else { "anaya" }
$PgDump = if ($env:PG_BIN) { Join-Path $env:PG_BIN "pg_dump.exe" } else { "pg_dump" }
$Psql   = if ($env:PG_BIN) { Join-Path $env:PG_BIN "psql.exe" } else { "psql" }
$MongoDump = if ($env:MONGO_BIN) { Join-Path $env:MONGO_BIN "mongodump.exe" } else { "mongodump" }
$Stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$Out = if ($env:ANAYA_BACKUP_DIR) { $env:ANAYA_BACKUP_DIR } else { Join-Path "." "backups\$Stamp" }
New-Item -ItemType Directory -Force $Out | Out-Null
foreach ($db in $Dbs) {
  Write-Host "pg_dump $db"
  & $PgDump -d $db -Fc -f (Join-Path $Out "$db.dump")
  if ($LASTEXITCODE -ne 0) { throw "pg_dump failed: $db" }
}
if (Get-Command $MongoDump -ErrorAction SilentlyContinue) {
  $uri = if ($env:MONGO_URI) { $env:MONGO_URI } else { "mongodb://localhost:27017" }
  & $MongoDump --uri=$uri --out=(Join-Path $Out "mongo") | Out-Null
  if ($LASTEXITCODE -ne 0) { throw "mongodump failed" }
} else {
  Write-Warning "mongodump not found - MongoDB (Reporting) NOT backed up"
}
$lines = @("anaya backup manifest", "created: $Stamp host: $($env:PGHOST):$($env:PGPORT) user: $($env:PGUSER)",
  "databases: $($Dbs -join ' ')")
foreach ($db in $Dbs) {
  $lines += "[$db] schema_version:"
  $versions = & $Psql -d $db -t -A -c "SELECT file_name FROM public.schema_version ORDER BY file_name" 2>$null
  $lines += if ($versions) { $versions | ForEach-Object { "  $_" } } else { "  (unavailable)" }
}
$lines += "config keys to restore from vault/env (values never in backup):"
$lines += "  Jwt__SigningKey ConnectionStrings__<Service> RabbitMQ__Password OAuth__ClientSecret Invite__* (when frozen)"
$lines | Set-Content (Join-Path $Out "manifest.txt")
Get-ChildItem (Join-Path $Out "*.dump") | ForEach-Object {
  "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)"
} | Set-Content (Join-Path $Out "SHA256SUMS")
Write-Host "backup complete: $Out"
