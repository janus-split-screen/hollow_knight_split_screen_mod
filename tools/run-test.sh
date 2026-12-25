#!/usr/bin/env bash
# Runs the dev copy with the test harness in a window, with its own Proton prefix and saves.
set -eu
. "$(dirname "${BASH_SOURCE[0]}")/env.sh"
export HKSS_PORT=${HKSS_PORT:-47800} STEAM_COMPAT_DATA_PATH=$DEV/compat-test
mkdir -p "$STEAM_COMPAT_DATA_PATH"
cd "$DEV/game"
exec "$PROTON" run ./hollow_knight.exe -screen-fullscreen 0 -screen-width ${W:-1280} -screen-height ${H:-720}
