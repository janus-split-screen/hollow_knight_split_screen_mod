#!/usr/bin/env bash
# Runs the Janus handler in janus/ in a real Janus session on an invisible screen: no sound, network, real controllers or real saves.
# The controllers are virtual ones made like Janus makes them (/dev/uinput). The desktop can see them too, so the tests only move
# their sticks a little, less than any dead zone; buttons come from the harness inside the game.
# The Steam libraries are read-only, but for the runtimes and Proton, which lock their own files at every start.
# Usage: PLAYERS=Ann,Bo [OPTIONS="key=value;..."] [STACKED=1] [SPARES=2] [PLAIN=1] janus-session.sh     PLAIN=1: without the harness.
# The player OWNER is the Steam account's own profile. SPARES: controllers for players who may join later.
# Lines in $DEV/janus-command: "stick PLAYER X" (-1 to 1), "snippet DLL SECONDS" (answer in $DEV/janus-answer), "stop".
set -eu
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"; unset WINEDLLOVERRIDES
export JANUS=${JANUS:-$HOME/.local/opt/janus} PLAYERS=${PLAYERS:-Ann,Bo} PYTHONDONTWRITEBYTECODE=1 HERE DEV
STEAM=$(readlink -f "$HOME/.local/share/Steam"); LIBRARY=${LIBRARY:-$STEAM}
RUN=$(mktemp -d /tmp/hkss-run.XXXXXX); chmod 700 "$RUN"; export COMMAND=$DEV/janus-command; rm -f "$COMMAND" "$DEV/janus-answer"
trap 'for p in ${PADS:-} ${PID:-}; do kill "$p" 2>/dev/null || true; done; rm -rf -- "$RUN"' EXIT; trap 'exit 143' TERM INT
H=$DEV/janus-home; mkdir -p "$H/.local/share" "$H/.config/janus/games"; ln -sfn "$STEAM" "$H/.local/share/Steam"
# Proton wants Steam's client library, but there is no running Steam to be found (no pipe, no pid).
mkdir -p "$H/.steam"; ln -sfn "$STEAM" "$H/.steam/steam"; ln -sfn "$STEAM" "$H/.steam/root"; ln -sfn "$STEAM/linux64" "$H/.steam/sdk64"; ln -sfn "$STEAM/linux32" "$H/.steam/sdk32"
G=$H/.config/janus/games/hk-split-screen; rm -rf -- "$G"; cp -r "$HERE/../janus/hk-split-screen" "$G"
# No network in here: the handler falls back to what it has downloaded before, which is the build in the dev copy.
M=$H/.local/share/janus/mods/367520/split-screen; rm -rf -- "$M"; mkdir -p "$M"
cp "$DEV/game/BepInEx/plugins/SplitScreen.dll" "$M/"; echo dev > "$M/current.txt"
if [ -z "${PLAIN:-}" ]; then
  cp "$DEV/game/BepInEx/plugins/SplitScreenHarness.dll" "$M/"
  sed -i 's|^\(Game.bepinexPlugins = \[.*\)\];|\1, "~/.local/share/janus/mods/367520/split-screen/SplitScreenHarness.dll"];|' "$G/handler.js"
  export HKSS_PORT=47812 HKSS_REAL=1
fi
python3 "$HERE/janus_pads.py" "$RUN/pads" "$(($(tr -dc , <<< "$PLAYERS" | wc -c) + 1 + ${SPARES:-0}))" & PADS=$!
for _ in $(seq 50); do [ -s "$RUN/pads" ] && break; sleep 0.1; done
export NODES=$(cat "$RUN/pads")
export HOME=$H XDG_RUNTIME_DIR=$RUN XDG_CONFIG_HOME=$H/.config XDG_DATA_HOME=$H/.local/share XDG_CACHE_HOME=$H/.cache RUN
unset DISPLAY WAYLAND_DISPLAY DBUS_SESSION_BUS_ADDRESS XAUTHORITY SESSION_MANAGER SteamClientLaunch
export PULSE_SERVER=unix:/nonexistent ALSA_CONFIG_PATH=$DEV/silent-asound.conf PRESSURE_VESSEL_FILESYSTEMS_RW=$DEV
hide=(--tmpfs /dev/input --perms 1777 --tmpfs /tmp --perms 1777 --dir /tmp/.X11-unix --bind "$RUN" "$RUN")
for n in $NODES; do hide+=(--dev-bind "${n#*=}" "${n#*=}"); done
for d in /dev/uinput /dev/hidraw*; do [ -e "$d" ] && hide+=(--dev-bind /dev/null "$d"); done
for d in $(printf '%s\n' "$STEAM" "$LIBRARY" | sort -u); do hide+=(--ro-bind "$d" "$d"); for r in "$d"/steamapps/common/SteamLinuxRuntime* "$d"/steamapps/common/Proton*; do [ -d "$r" ] && hide+=(--bind "$r" "$r"); done; done
# What Steam leaves behind after the game's first start: NEVER_STARTED=1 leaves it out.
A=$LIBRARY/steamapps; mkdir -p "$DEV/janus-compat"; printf '%s\n' test "$(dirname "$PROTON")/files/share/fonts/" > "$DEV/janus-compat/config_info"
hide+=(--tmpfs "$A/compatdata" --tmpfs "$A/shadercache"); [ -n "${NEVER_STARTED:-}" ] || hide+=(--bind "$DEV/janus-compat" "$A/compatdata/367520")
ulimit -c 0
bwrap --dev-bind / / --proc /proc --unshare-pid --unshare-net "${hide[@]}" --die-with-parent -- \
  dbus-run-session --config-file="$HERE/dbus-empty.conf" -- kwin_wayland --virtual --xwayland --no-lockscreen --no-global-shortcuts \
  --width 1920 --height 1080 --socket hkss-janus --exit-with-session "python3 $HERE/janus_session.py" &
PID=$!
wait "$PID"
