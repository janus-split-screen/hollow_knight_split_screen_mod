#!/usr/bin/env bash
# Tests installer/install_linux.sh (Linux and macOS) against stand-ins for Steam and the game. Downloads the real BepInEx.
# Nothing outside a temporary folder is touched.
set -u
REPO_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
T=$(mktemp -d "${TMPDIR:-/tmp}/installer-test.XXXXXX"); T=$(cd "$T" && pwd -P); trap 'rm -rf -- "$T"' EXIT
conf() { sed -n "s/^$1=//p" "$REPO_DIR/installer/game.conf" | tr -d '\r'; }
APPID=$(conf APPID) FOLDER=$(conf FOLDER) EXE_WIN=$(conf EXE_WIN) EXE_LINUX=$(conf EXE_LINUX) SAVES=$(conf SAVES)
cp -R "$REPO_DIR/installer" "$T/pkg"; printf 'the mod' > "$T/pkg/SplitScreen.dll"
FAILED=0
check() { if eval "$2" >/dev/null 2>&1; then echo "  ok    $1"; else echo "  FAIL  $1"; FAILED=1; fi; }

make_game() { # name linux|windows|macos launch-options|none
  H="$T/$1"; mkdir -p "$H"
  if [ "$2" = macos ]; then ROOT="$H/Library/Application Support/Steam"; else ROOT="$H/.local/share/Steam"; fi
  LIB="$H/My Library"; G="$LIB/steamapps/common/$FOLDER"; V="$ROOT/userdata/111/config/localconfig.vdf"
  mkdir -p "$G" "$ROOT/steamapps" "${V%/*}"
  printf '"libraryfolders"\n{\n\t"0"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n\t"1"\n\t{\n\t\t"path"\t\t"%s"\n\t}\n}\n' "$ROOT" "$LIB" > "$ROOT/steamapps/libraryfolders.vdf"
  printf '"AppState"\n{\n\t"appid"\t\t"%s"\n\t"installdir"\t\t"%s"\n}\n' "$APPID" "$FOLDER" > "$LIB/steamapps/appmanifest_$APPID.acf"
  case $2 in linux) : > "$G/$EXE_LINUX" ;; windows) : > "$G/$EXE_WIN" ;; macos) mkdir -p "$G/$FOLDER.app/Contents" ;; esac
  {
    printf '"UserLocalConfigStore"\n{\n\t"Software"\n\t{\n\t\t"Valve"\n\t\t{\n\t\t\t"Steam"\n\t\t\t{\n\t\t\t\t"apps"\n\t\t\t\t{\n'
    printf '\t\t\t\t\t"440"\n\t\t\t\t\t{\n\t\t\t\t\t\t"LaunchOptions"\t\t"-novid"\n\t\t\t\t\t}\n'
    [ "$3" = none ] || printf '\t\t\t\t\t"%s"\n\t\t\t\t\t{\n\t\t\t\t\t\t"LaunchOptions"\t\t"%s"\n\t\t\t\t\t}\n' "$APPID" "$3"
    printf '\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n'
  } > "$V"
}
# Nothing to download from: the copy of the mod beside the installer is used.
mkdir "$T/bin"
run() { HOME="$H" XDG_DATA_HOME= XDG_CONFIG_HOME= NO_STEAM_CHECK=1 OS_NAME=$OSN MOD_URL="file://$T/nothing" bash "$T/pkg/install_linux.sh" --yes "$@"; }
option() { awk -v id="\"$APPID\"" 'index($0, id) { a=1 } a && /"LaunchOptions"/ { sub(/^[ \t]*"LaunchOptions"[ \t]*/, ""); print; exit }' "$V"; }
installed() { cmp -s "$G/BepInEx/plugins/SplitScreen.dll" "$T/pkg/SplitScreen.dll"; }

OSN=$(uname -s)
if [ "$OSN" = Darwin ]; then
  echo "== macOS"; make_game mac macos none
  mkdir -p "$H/Library/Application Support/unity.Team Cherry.$SAVES"; : > "$H/Library/Application Support/unity.Team Cherry.$SAVES/user1.dat"
  run; check "finds the game and installs" installed
  check "loader" '[ -f "$G/libdoorstop.dylib" ] && [ -x "$G/run_bepinex.sh" ] && grep -q "^executable_name=\"$FOLDER.app\"" "$G/run_bepinex.sh"'
  check "launch option" '[ "$(option)" = "\"\\\"$G/run_bepinex.sh\\\" %command%\"" ]'
  check "saves backed up" '[ -f "$H/Library/Application Support/unity.Team Cherry.$SAVES-before-split-screen/user1.dat" ]'
  run --uninstall; check "uninstall" '[ "$(option)" = "\"\"" ] && [ ! -e "$G/BepInEx" ] && [ ! -e "$G/libdoorstop.dylib" ]'
else
  echo "== Linux"; make_game linux linux none
  run; check "finds the game and installs" installed
  check "loader" '[ -f "$G/libdoorstop.so" ] && [ -x "$G/run_bepinex.sh" ] && grep -q "^executable_name=\"$EXE_LINUX\"" "$G/run_bepinex.sh"'
  check "hidden manager object" 'grep -q "HideManagerGameObject = true" "$G/BepInEx/config/BepInEx.cfg"'
  check "launch option" '[ "$(option)" = "\"./run_bepinex.sh %command%\"" ]'
  check "other games untouched" 'grep -q -- "-novid" "$V"'
  cp "$V" "$T/once.vdf"; run; check "a second run changes nothing" 'cmp -s "$V" "$T/once.vdf"'
  run --uninstall; check "uninstall" '[ "$(option)" = "\"\"" ] && [ ! -e "$G/BepInEx" ] && [ ! -e "$G/run_bepinex.sh" ] && [ -f "$G/$EXE_LINUX" ]'

  echo "== Linux, own launch options"; make_game own linux 'gamemoderun %command% -x'
  run; check "kept around ours" '[ "$(option)" = "\"gamemoderun ./run_bepinex.sh %command% -x\"" ]'
  run --uninstall; check "back as before" '[ "$(option)" = "\"gamemoderun %command% -x\"" ]'
  make_game args linux '-popupwindow'; run; check "arguments only" '[ "$(option)" = "\"./run_bepinex.sh %command% -popupwindow\"" ]'

  echo "== Windows version under Proton"; make_game proton windows 'PROTON_LOG=1 %command%'
  run; check "loader" 'installed && [ -f "$G/winhttp.dll" ] && [ ! -e "$G/run_bepinex.sh" ]'
  check "launch option" '[ "$(option)" = "\"WINEDLLOVERRIDES=\\\"winhttp=n,b\\\" PROTON_LOG=1 %command%\"" ]'
  run --uninstall; check "uninstall" '[ "$(option)" = "\"PROTON_LOG=1 %command%\"" ] && [ ! -e "$G/winhttp.dll" ]'

  echo "== Started from a file manager: no terminal"; make_game files linux none
  # No real terminal may open: the desktop is hidden, and every name the installer knows is a stand-in.
  for n in xdg-terminal-exec konsole gnome-terminal ptyxis kgx xfce4-terminal mate-terminal lxterminal tilix kitty alacritty foot wezterm x-terminal-emulator xterm; do
    printf '#!/bin/sh\necho %s >> "%s"\nexit 1\n' "$n" "$T/terminal.log" > "$T/bin/$n"; chmod +x "$T/bin/$n"
  done
  printf '#!/bin/sh\nshift\necho opened >> "%s"\n"$@"\nexit 1\n' "$T/terminal.log" > "$T/bin/fake-terminal"; chmod +x "$T/bin/fake-terminal"
  PATH="$T/bin:$PATH" HOME="$H" XDG_DATA_HOME= XDG_CONFIG_HOME= NO_STEAM_CHECK=1 DISPLAY=:none WAYLAND_DISPLAY= TERMINAL="$T/bin/fake-terminal" MOD_URL="file://$T/nothing" bash "$T/pkg/install_linux.sh" </dev/null >/dev/null 2>&1
  check "opens one terminal, only one, and installs there" '[ "$(cat "$T/terminal.log")" = opened ] && installed'

  echo "== BepInEx and another mod already there"; make_game other linux none
  mkdir -p "$G/BepInEx/core" "$G/BepInEx/plugins" "$G/BepInEx/config"; : > "$G/BepInEx/core/BepInEx.dll"; : > "$G/libdoorstop.so"; : > "$G/BepInEx/plugins/Other.dll"
  echo 'executable_name=""' > "$G/run_bepinex.sh"; printf '[Chainloader]\nHideManagerGameObject = false\n[X]\na = 1\n' > "$G/BepInEx/config/BepInEx.cfg"
  run; check "only the setting changed" 'installed && grep -q "HideManagerGameObject = true" "$G/BepInEx/config/BepInEx.cfg" && grep -q "a = 1" "$G/BepInEx/config/BepInEx.cfg"'
  run --uninstall; check "their BepInEx stays" '[ -f "$G/BepInEx/core/BepInEx.dll" ] && [ -f "$G/BepInEx/plugins/Other.dll" ] && [ ! -e "$G/BepInEx/plugins/SplitScreen.dll" ]'
fi
[ $FAILED = 0 ] && echo "All passed." || echo "Something failed."
exit $FAILED
