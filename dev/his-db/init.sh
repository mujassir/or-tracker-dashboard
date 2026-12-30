#!/bin/bash
# One-time set-up of the dev HIS database: SENTRY, HISGENX (schema from HIS), test data, and the app's read-only login.
# Runs in the his-db-init container. If HISGENX is already there, only the ER module's part runs (delete the volume to start again).
set -euo pipefail
SQL="/opt/mssql-tools18/bin/sqlcmd -C -S his-db -U sa -P $MSSQL_SA_PASSWORD -b"

# The ER module: its tables when missing, and its test data written again around the current time, as its board shows who is in the ER now.
er() {
  if [ ! -f /scripts/generated/50-er-schema.sql ] || [ ! -f /scripts/generated/60-er-seed.sql ]; then
    echo "No ER scripts: the ER pages will have no tables. Run: python3 dev/his-db/build.py --er /path/to/HISGENX_script.sql" >&2; return 0
  fi
  echo "ER tables and test data"
  $SQL -I -i /scripts/generated/50-er-schema.sql >/dev/null
  $SQL -I -i /scripts/generated/60-er-seed.sql >/dev/null
}

for i in $(seq 1 60); do
  $SQL -Q "SELECT 1" >/dev/null 2>&1 && break
  echo "Waiting for SQL Server ($i)..."; sleep 3
done

if [ "$($SQL -h -1 -W -Q "SET NOCOUNT ON; SELECT CASE WHEN DB_ID('HISGENX') IS NULL THEN 0 ELSE 1 END")" = "1" ]; then
  echo "HISGENX already exists."; er; exit 0
fi

for f in /scripts/generated/10-sentry.sql /scripts/generated/20-schema.sql /scripts/generated/30-seed.sql; do
  [ -f "$f" ] || { echo "Missing $f. Run: python3 dev/his-db/build.py /path/to/HISGENX_script.sql" >&2; exit 1; }
  echo "Running $(basename "$f")"; $SQL -I -i "$f" >/dev/null
done
er
echo "Running 40-readonly-login.sql"; $SQL -v RO_PASSWORD="$RO_PASSWORD" -i /scripts/40-readonly-login.sql >/dev/null
echo "Dev HIS database ready."
