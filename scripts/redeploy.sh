#!/usr/bin/env bash
# Rebuilds the MatBiz image from this folder and redeploys the stack "local" (docker-compose.local.yml).
#   ./scripts/redeploy.sh          rebuild + recreate, keep data
#   ./scripts/redeploy.sh --fresh  also delete the data and database volumes
# The build needs NUGET_AUTH_TOKEN (read:packages for GitHub Packages); without it the token of the GitHub CLI is taken.
set -euo pipefail
cd "$(dirname "$0")/.."

if [[ -z "${NUGET_AUTH_TOKEN:-}" ]]; then
  NUGET_AUTH_TOKEN="$(gh auth token)"
  export NUGET_AUTH_TOKEN
fi

if [[ "${1:-}" == "--fresh" ]]; then
  docker compose -f docker-compose.local.yml down -v
fi

docker compose -f docker-compose.local.yml up -d --build --remove-orphans
echo
echo "MatBiz local-$(date -u +%Y%m%d) is running on http://localhost:2501"
