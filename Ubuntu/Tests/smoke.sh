#!/usr/bin/env bash
# Read-only acceptance check on a logged-in GNOME session on the 83DG.
set -eu -o pipefail
"${1:-legion-toolkit}" --status | python3 -c '
import json, sys
m = json.load(sys.stdin)
assert m["model"] == "83DG", m
assert m["state"]["power"] in ("balanced", "low-power", "performance", "custom", "max-power")
assert m["state"]["charge"] in m["state"]["modes"]
assert m["state"]["design"] > 0
assert m["sensors"]["cpuTemp"] > 0 and m["sensors"]["memoryTotal"] > 0
assert m["panel"]["width"] > 0 and m["panel"]["height"] > 0
print("PASS 83DG telemetry, charge and power mode, and GNOME display discovery")
'
