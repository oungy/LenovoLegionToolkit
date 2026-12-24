#!/usr/bin/env bash
set -euo pipefail
deb="$1"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
dpkg-deb --extract "$deb" "$tmp"
test "$(dpkg-deb -f "$deb" Architecture)" = amd64
size=$(dpkg-deb -f "$deb" Installed-Size)
if [[ ! $size =~ ^[1-9][0-9]*$ ]]; then
    echo "Missing or invalid Installed-Size (required by Ubuntu aptdaemon)" >&2
    exit 1
fi
payload=$(find "$tmp/usr" -type f -printf '%s\n' | awk '{n += $1} END {print int((n+1023)/1024)}')
entries=$(find "$tmp/usr" -printf x | wc -c)
(( size >= payload && size <= payload + entries ))
test -L "$tmp/usr/bin/legion-toolkit"
cd "$tmp"
desktop-file-validate usr/share/applications/legion-toolkit.desktop
python3 -IB - <<'PY'
from pathlib import Path
import xml.etree.ElementTree as ET
import configparser
import shlex
policy = ET.parse('usr/share/polkit-1/actions/org.legionlinux.toolkit.policy')
actions = policy.findall('action')
assert {a.get('id') for a in actions} == {'org.legionlinux.toolkit.' + n for n in ('charge', 'usb', 'fnlock', 'custom', 'cpu', 'backup', 'monitor', 'limits', 'cooling', 'clock')}
for a in actions:
    if a.get('id').endswith(('.cpu', '.backup', '.limits', '.cooling', '.clock')):
        assert a.findtext('defaults/allow_active') == 'auth_admin'
    assert a.findtext('defaults/allow_inactive') == 'no'
    assert a.findtext('defaults/allow_any') == 'no'
    if a.get('id').endswith('.monitor'):
        assert a.findtext('defaults/allow_active') == 'yes'
    else:
        assert a.findtext('defaults/allow_active') in ('auth_admin_keep', 'auth_admin')
conf = ET.parse('usr/share/dbus-1/system.d/org.legionlinux.Toolkit.conf')
assert conf.find("policy[@user='root']/allow").get('own') == 'org.legionlinux.Toolkit'
service = configparser.ConfigParser()
service.read('usr/share/dbus-1/system-services/org.legionlinux.Toolkit.service')
launch = service['D-BUS Service']
assert launch['User'] == 'root'
args = shlex.split(launch['Exec'])
assert args[:2] == ['/usr/bin/python3', '-I'] and Path('.' + args[-1]).is_file()
for module in ('cpu_power.py', 'cpu_client.py', 'gpu_clock.py', 'tuning.py'):
    assert Path('usr/lib/legion-toolkit', module).is_file()
assert not any(p.name.endswith('.pdb') for p in Path('.').rglob('*'))
PY
env -u DOTNET_ROOT -u LD_LIBRARY_PATH PATH=/usr/bin:/bin ./usr/lib/legion-toolkit/legion-toolkit --help
echo "PASS: launcher, self-contained runtime, D-Bus activation, polkit policy"
