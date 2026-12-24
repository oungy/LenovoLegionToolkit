#!/usr/bin/env bash
# Run as an ordinary user. The .NET runtime is bundled, no global SDK required at runtime.
set -euo pipefail
cd "$(dirname "$0")/../.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
app="$stage/usr/lib/legion-toolkit"
doc="$stage/usr/share/doc/legion-toolkit"
files=Ubuntu/Packaging
ver=$(awk '$1=="Version:" {print $2}' "$files/control")
mkdir -p "$stage"/{DEBIAN,usr/bin} "$doc" outputs
dotnet publish Ubuntu/App/Legion.Desktop.csproj -r linux-x64 -c Release --self-contained true \
    -p:DebugType=None -p:DebugSymbols=false -o "$app" "$@"
install -m 644 Ubuntu/Platform/service.py Ubuntu/Platform/{cpu_power,tuning,gpu_clock}.py "$app/"
ln -s ../lib/legion-toolkit/legion-toolkit "$stage/usr/bin/legion-toolkit"
install -Dm644 "$files/control" "$stage/DEBIAN/control"
install -Dm644 "$files/legion-toolkit.desktop" "$stage/usr/share/applications/legion-toolkit.desktop"
install -Dm644 assets/logo.png "$stage/usr/share/icons/hicolor/256x256/apps/legion-toolkit.png"
for item in system-services/org.legionlinux.Toolkit.service system.d/org.legionlinux.Toolkit.conf; do
    install -Dm644 "$files/${item##*/}" "$stage/usr/share/dbus-1/$item"
done
install -Dm644 "$files/org.legionlinux.toolkit.policy" "$stage/usr/share/polkit-1/actions/org.legionlinux.toolkit.policy"
install -m644 LICENSE "$doc/copyright"
install -m644 NOTICE "$doc/"
if [[ -f Ubuntu/README.md ]]; then install -m644 Ubuntu/README.md "$doc/"; fi
if [[ -f Ubuntu/NOTICES.md ]]; then install -m644 Ubuntu/NOTICES.md "$doc/"; fi
# Include the native libraries’ redistribution notices from the actual restore.
python3 - "$doc" <<'COPY'
import json
from pathlib import Path
import shutil
import sys

assets = json.loads(Path("Ubuntu/App/obj/project.assets.json").read_text())
versions = {key.split("/")[0].lower(): key.split("/")[1] for key in assets["libraries"]}
for framework in assets["project"]["frameworks"].values():
    for item in framework.get("downloadDependencies", []):
        versions[item["name"].lower()] = item["version"].strip("[]").split(",")[0]
for name in ("microsoft.netcore.app.runtime.linux-x64", "skiasharp.nativeassets.linux",
             "harfbuzzsharp.nativeassets.linux"):
    base = next(p for f in assets["packageFolders"] if (p := Path(f) / name / versions[name]).is_dir())
    for pattern in ("LICENSE*", "THIRD-PARTY*"):
        file = next(base.glob(pattern))
        shutil.copyfile(file, Path(sys.argv[1]) / (name + "-" + file.name))
COPY
# Debian Installed-Size counts the unpacked payload, rounded up per entry in KiB.
size=$(find "$stage/usr" -printf '%y %s\n' | awk '
    { total += ($1 == "f" || $1 == "l") ? int(($2+1023)/1024) : 1 }
    END { print total }')
printf 'Installed-Size: %s\n' "$size" >> "$stage/DEBIAN/control"
find "$app" -type f ! -name legion-toolkit -exec chmod 644 {} +
chmod -R go-w "$stage"
chmod 755 "$stage"
dpkg-deb --root-owner-group -Zxz -z4 --threads-max=2 --build "$stage" "outputs/legion-toolkit_${ver}_amd64.deb"
