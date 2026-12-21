#!/usr/bin/env bash
# Runs App Rack in Docker on http://127.0.0.1:8450 (data in ./data, settings from .env when present).
#   ./run.sh            build and run in the foreground (Ctrl+C stops it)
#   ./run.sh -d         build and run in the background
#   ./run.sh --stop     stop the background container
#   PORT=8450 and HOST=127.0.0.1 are the defaults (HOST=0.0.0.0 makes it reachable from your network).
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"

if [[ "${1:-}" == "--stop" ]]; then
  exec docker compose down
fi

exec docker compose up --build "$@"
