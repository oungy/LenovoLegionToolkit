#!/usr/bin/env bash
# No registration, signing, modprobe or writes to the running kernel.
set -euo pipefail
deb="$1"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
dpkg-deb -R "$deb" "$tmp"
test "$(dpkg-deb -f "$deb" Package)" = legion-83dg-dkms
test "$(dpkg-deb -f "$deb" Architecture)" = amd64
ver=$(dpkg-deb -f "$deb" Version)
for hook in postinst prerm; do
    test -x "$tmp/DEBIAN/$hook"
    sh -n "$tmp/DEBIAN/$hook"
done
src="$tmp/usr/src/legion-83dg-$ver"
# DKMS may be invoked from anywhere, including / during package installation.
# A PWD-dependent override would point Kbuild at an unrelated directory.
mkdir "$tmp/caller"
cd "$tmp/caller"
kernelver=$(uname -r)
source "$src/dkms.conf"
[[ $PACKAGE_NAME == legion-83dg && $PACKAGE_VERSION == "$ver" && $AUTOINSTALL == yes ]]
bash -ec "${MAKE[0]:-make -C /lib/modules/$kernelver/build M=$src}"
ko="$src/${BUILT_MODULE_NAME[0]}.ko"
test "$(modinfo -F name "$ko")" = legion_83dg
test "$(modinfo -F vermagic "$ko" | cut -d' ' -f1)" = "$kernelver"
echo 'PASS: DKMS package layout, maintainer hooks and module build for running kernel'
