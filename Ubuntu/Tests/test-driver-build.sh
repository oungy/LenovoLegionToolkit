#!/usr/bin/env bash
# Build out of tree, including when the checkout path contains spaces.
set -euo pipefail
src=$(cd "$(dirname "$0")/../Driver" && pwd)
build=$(mktemp -d)
trap 'rm -rf "$build"' EXIT
cp "$src"/{Makefile,legion_83dg.c,protocol.h} "$build"
make -C "/lib/modules/${1:-$(uname -r)}/build" M="$build" W=1 KCFLAGS=-Werror modules
modinfo "$build/legion_83dg.ko" | grep -F 'wmi:92549549-4BDE-4F06-AC04-CE8BF898DBAA'
test "$(modinfo -F name "$build/legion_83dg.ko")" = legion_83dg
echo "PASS: 83DG WMI module compiled (not loaded)"
