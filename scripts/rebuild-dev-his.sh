#!/usr/bin/env bash
# Rebuild the generated HIS scripts (schema + journey seed) and recreate the Docker HIS volume.
# Usage:
#   ./scripts/rebuild-dev-his.sh /path/to/HISGENX_script.sql
#   ./scripts/rebuild-dev-his.sh --seed-only          # refresh 30-seed.sql only, then recreate the volume
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

if [[ "${1:-}" == "--seed-only" ]]; then
  python3 dev/his-db/build.py --seed-only
elif [[ $# -ge 1 ]]; then
  python3 dev/his-db/build.py "$1"
else
  echo "Usage: $0 /path/to/HISGENX_script.sql | --seed-only" >&2
  exit 1
fi

echo "Recreating Docker stack so his-db-init reloads SENTRY, HISGENX and the seed…"
docker compose down -v
docker compose up -d --build
echo "Open http://localhost:5250  (admin / 123). See docs/seed-journey.md for checks."
