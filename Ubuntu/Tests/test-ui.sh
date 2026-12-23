#!/usr/bin/env bash
# Launch under private X11 and D-Bus. The system bus is also redirected before app startup.
set -euo pipefail
if [[ ${1:-} != --inside ]]; then
    export LLT_TEST_BUS_PARENT="${DBUS_SESSION_BUS_ADDRESS:-}"
    exec xvfb-run -a -s "-screen 0 1600x1000x24 -nolisten tcp" dbus-run-session --config-file="$(dirname "$0")/private-bus.conf" -- "$0" --inside "$1"
fi
[[ -n ${DBUS_SESSION_BUS_ADDRESS:-} && -v LLT_TEST_BUS_PARENT &&
   "$DBUS_SESSION_BUS_ADDRESS" != "$LLT_TEST_BUS_PARENT" ]] || exit 2
exe=$2
tmp=$(mktemp -d)
export XDG_CONFIG_HOME="$tmp/config" XDG_CACHE_HOME="$tmp/cache" XDG_DATA_HOME="$tmp/data"
export DBUS_SYSTEM_BUS_ADDRESS="$DBUS_SESSION_BUS_ADDRESS" GDK_BACKEND=x11
unset WAYLAND_DISPLAY
mkdir -p "$XDG_CONFIG_HOME" "$XDG_CACHE_HOME" "$XDG_DATA_HOME"
python3 -I "$(dirname "$0")/fake_mutter.py" >"$tmp/writes" &
peer=$!
"$exe" &
app=$!
trap 'kill "$app" "$peer" 2>/dev/null || true; rm -rf "$tmp"' EXIT
id=$(timeout 12 xdotool search --sync --onlyvisible --name 'Lenovo Legion Toolkit' | head -1)
sleep 2
click() { xdotool mousemove --window "$id" "$1" "$2" click 1; sleep 0.35; }
click 42 155
click 42 235
click 42 317
click 42 670
click 1165 165
click 1165 165
click 1170 555
popup=$(timeout 2 xdotool search --sync --onlyvisible --name 'Fn . Q' | head -1)
geometry=$(xdotool getwindowgeometry --shell "$popup")
for value in X=650 Y=920 WIDTH=300 HEIGHT=64; do
    grep -qx "$value" <<<"$geometry"
done
sleep 1.2
if xdotool search --onlyvisible --name 'Fn . Q' >/dev/null; then
    echo 'mode overlay did not dismiss'
    exit 1
fi
echo "PASS: bottom center overlay, original size and automatic dismissal"
click 42 755
click 42 82
sleep 1
if [[ -s "$tmp/writes" ]];then
    echo "Unexpected write on launch or navigation"
    cat "$tmp/writes"
    exit 1
fi
click 1090 450
sleep 1
cat "$tmp/writes"
test "$(grep -c '^SetBacklight' "$tmp/writes")" -eq 1
echo "PASS: no writes on navigation, exactly one on deliberate brightness input"
