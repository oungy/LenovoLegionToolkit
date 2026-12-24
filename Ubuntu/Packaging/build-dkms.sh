#!/usr/bin/env bash
# Build only the optional WMI source package. Signing is done by the host's DKMS.
set -euo pipefail
cd "$(dirname "$0")/../.."
# A desktop-only release does not require rebuilding or signing the module.
version=$(awk -F'"' '/^PACKAGE_VERSION=/ {print $2}' Ubuntu/Driver/dkms.conf)
[[ $version =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
src="$stage/usr/src/legion-83dg-$version"
doc="$stage/usr/share/doc/legion-83dg-dkms"
mkdir -p "$stage/DEBIAN" "$doc" "$src" outputs
install -m644 Ubuntu/Driver/{Makefile,legion_83dg.c,protocol.h,dkms.conf} "$src"
cat > "$doc/copyright" <<'LICENSE'
Legion Toolkit for Ubuntu contributors
The optional kernel module is licensed under the GNU General Public License,
version 2 or (at your option) any later version.
On Debian systems see /usr/share/common-licenses/GPL-2.
LICENSE
cat >"$stage/DEBIAN/control" <<CONTROL
Package: legion-83dg-dkms
Version: $version
Architecture: amd64
Section: kernel
Priority: optional
Maintainer: Legion Toolkit Ubuntu contributors <175052914+oungy@users.noreply.github.com>
Depends: dkms (>= 3.0), make, gcc
Installed-Size: $(du -sk "$stage/usr" | cut -f1)
Description: Optional Legion 83DG WMI controls for NMCN28WW
 Adds an interface for custom CPU and GPU firmware parameters, fan
 tachometers, shared level curves and full speed. Requires matching kernel
 headers. Secure Boot requires a trusted module-signing key.
CONTROL
cat >"$stage/DEBIAN/postinst" <<'HOOK'
#!/bin/sh
set -e
if [ "$1" = configure ]; then
    /usr/lib/dkms/common.postinst legion-83dg @VERSION@ "" amd64 "$2"
fi
HOOK
cat >"$stage/DEBIAN/prerm" <<'HOOK'
#!/bin/sh
set -e
case "$1" in
    remove|upgrade|deconfigure)
        if [ -d /var/lib/dkms/legion-83dg/@VERSION@ ]; then
            dkms remove -m legion-83dg -v @VERSION@ --all
        fi
        ;;
esac
HOOK
sed -i "s/@VERSION@/$version/g" "$stage/DEBIAN/"{postinst,prerm}
chmod 755 "$stage" "$stage/DEBIAN/"{postinst,prerm}
chmod -R go-w "$stage"
dpkg-deb --root-owner-group --build "$stage" "outputs/legion-83dg-dkms_${version}_amd64.deb"
