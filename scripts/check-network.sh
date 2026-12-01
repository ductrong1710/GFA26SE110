#!/bin/bash
set -euo pipefail
# Read-only configured-interface/PHY diagnostics; no radio changes or Tello commands.
[[ $# == 1 ]] || { echo 'Usage: bash check-network.sh /etc/pi-gateway/gateway.json (load gateway environment first)' >&2; exit 2; }
exec "${PI_GATEWAY_PYTHON:-/opt/pi-gateway/venv/bin/python}" -m gateway.main --config "$1" diagnose
