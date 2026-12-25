#!/usr/bin/env bash
# Runs the dev copy with the test harness in a virtual, invisible KWin session. It has its own
# runtime directory, home, D-Bus, Proton prefix and no sound, and it sees no input devices at all:
# neither real controllers nor virtual ones that belong to other projects.
set -eu
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"
export HKSS_PORT=${HKSS_PORT:-47800} STEAM_COMPAT_DATA_PATH=$DEV/compat-test
RUN=$(mktemp -d /tmp/hkss-run.XXXXXX); chmod 700 "$RUN"
trap 'rm -rf -- "$RUN"' EXIT
export HOME=$DEV/home XDG_RUNTIME_DIR=$RUN XDG_CONFIG_HOME=$DEV/home/.config XDG_DATA_HOME=$DEV/home/.local/share XDG_CACHE_HOME=$DEV/home/.cache
mkdir -p "$STEAM_COMPAT_DATA_PATH" "$XDG_CONFIG_HOME" "$XDG_DATA_HOME" "$XDG_CACHE_HOME"
unset DISPLAY WAYLAND_DISPLAY DBUS_SESSION_BUS_ADDRESS XAUTHORITY SESSION_MANAGER
export PULSE_SERVER=unix:/nonexistent ALSA_CONFIG_PATH=$DEV/silent-asound.conf
printf 'pcm.!default { type null }\nctl.!default { type null }\n' > "$ALSA_CONFIG_PATH"
cat > "$RUN/game.sh" <<EOF
#!/usr/bin/env bash
cd "$DEV/game" && exec "$PROTON" run ./hollow_knight.exe -screen-fullscreen 0 -screen-width ${W:-1280} -screen-height ${H:-720}
EOF
chmod +x "$RUN/game.sh"
hide=(--tmpfs /dev/input --tmpfs /run/udev --perms 1777 --tmpfs /tmp/.X11-unix)
for d in /dev/uinput /dev/hidraw*; do [ -e "$d" ] && hide+=(--dev-bind /dev/null "$d"); done
ulimit -c 0
bwrap --dev-bind / / "${hide[@]}" --die-with-parent -- \
  dbus-run-session --config-file="$HERE/dbus-empty.conf" -- kwin_wayland --virtual --xwayland --no-lockscreen --no-global-shortcuts \
  --width 1920 --height 1080 --socket hkss-test --exit-with-session "$RUN/game.sh"
