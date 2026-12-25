#!/usr/bin/env bash
# Plays the dev copy on the normal desktop, without the test harness. It has its own Proton prefix
# and saves, separate from the real game and from the tests. SDL_* hides Steam's virtual copies of
# controllers, so one controller doesn't count as two.
set -eu
. "$(dirname "${BASH_SOURCE[0]}")/env.sh"
unset HKSS_PORT
export STEAM_COMPAT_DATA_PATH=$DEV/play SDL_GAMECONTROLLER_IGNORE_DEVICES=0x28de/0x11ff
mkdir -p "$STEAM_COMPAT_DATA_PATH"
cd "$DEV/game"
exec "$PROTON" run ./hollow_knight.exe "$@"
