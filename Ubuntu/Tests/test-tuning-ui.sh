#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
if [[ ${1:-} != --inside ]]; then
    dotnet build Ubuntu/Tests/Ui "$@"
    export LLT_TEST_BUS_PARENT="${DBUS_SESSION_BUS_ADDRESS:-}"
    exec xvfb-run -a -s '-screen 0 1600x1000x24 -nolisten tcp' dbus-run-session \
        --config-file=Ubuntu/Tests/private-bus.conf -- Ubuntu/Tests/test-tuning-ui.sh --inside
fi
[[ -n ${DBUS_SESSION_BUS_ADDRESS:-} && -v LLT_TEST_BUS_PARENT &&
   "$DBUS_SESSION_BUS_ADDRESS" != "$LLT_TEST_BUS_PARENT" ]] || exit 2
tmp=$(mktemp -d)
export XDG_CONFIG_HOME="$tmp/config" XDG_CACHE_HOME="$tmp/cache" XDG_DATA_HOME="$tmp/data"
export DBUS_SYSTEM_BUS_ADDRESS="$DBUS_SESSION_BUS_ADDRESS" GDK_BACKEND=x11
unset WAYLAND_DISPLAY
mkdir -p "$XDG_CONFIG_HOME" "$XDG_CACHE_HOME" "$XDG_DATA_HOME"
touch "$tmp/private-ui"
python3 -IB - "$tmp/sys" <<'PY'
import sys
from pathlib import Path
sys.path.insert(0, 'Ubuntu/Tests')
from test_tuning import fixture, bridge_fixture
root=Path(sys.argv[1])
fixture(root)
bridge_fixture(root)
(root / "class/platform-profile/platform-profile-0/profile").write_text("balanced")
PY
python3 -IB Ubuntu/Tests/test-service.py mock-policy "$tmp/writes" &
policy=$!
python3 -IB Ubuntu/Tests/test-service.py ui-helper "$tmp/writes" &
service=$!
trap 'kill "$policy" "$service" 2>/dev/null || true; rm -rf "$tmp"' EXIT
timeout 55 Ubuntu/Tests/Ui/bin/Debug/net10.0/Ui "$tmp"
test "$(cat "$tmp/writes")" = 'custom 1'
