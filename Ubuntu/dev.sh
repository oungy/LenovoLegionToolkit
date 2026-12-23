#!/usr/bin/env bash
# Prefer the untracked project SDK when available. No administrator privileges needed.
set -eu
cd "$(dirname "$0")/.."
if [[ -x work/dotnet/dotnet ]]; then
    export DOTNET_ROOT="$PWD/work/dotnet"
    export PATH="$DOTNET_ROOT:$PATH"
    export DOTNET_CLI_HOME="$PWD/work/cli" NUGET_PACKAGES="$PWD/work/packages"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1
if [[ -f Ubuntu/App/obj/project.assets.json ]]; then
    exec dotnet run --no-restore --project Ubuntu/App -- "$@"
fi
exec dotnet run --project Ubuntu/App -- "$@"
