#!/usr/bin/env bash
# Installs the Split Screen mod on Linux (also Steam Deck) and, started by install_mac.command, on macOS: finds the game, puts BepInEx and the newest
# version of the mod in, and sets the Steam launch options. Run it again to update. What differs per game is in game.conf.
# Keep it working with macOS's bash 3.2.
set -u

usage() {
  cat <<EOF
Usage: bash install_linux.sh [options]
  --game-dir DIR     the game's folder, if it isn't found by itself
  --uninstall        take the mod out again
  --from FILE        install this SplitScreen.dll instead of downloading the newest one
  --no-launch-options   don't touch Steam's settings
  --yes              don't ask anything
EOF
}

HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
conf() { sed -n "s/^$1=//p" "$HERE/game.conf" | tr -d '\r' | head -n 1; }
NAME=$(conf NAME) REPO=$(conf REPO) APPID=$(conf APPID) FOLDER=$(conf FOLDER)
EXE_WIN=$(conf EXE_WIN) EXE_LINUX=$(conf EXE_LINUX) SAVES=$(conf SAVES)
[ -n "$NAME" ] && [ -n "$APPID" ] || { echo "game.conf is missing beside install_linux.sh. Unpack the whole installer first."; exit 1; }

BEPINEX=5.4.23.6
BEPINEX_URL=${BEPINEX_URL:-https://github.com/BepInEx/BepInEx/releases/download/v$BEPINEX}
SHA_linux=f8ac87a97fb1ef85451c04ace1fddb7dd7eb0b079c179b989d6bc462c98bd365
SHA_macos=2e711e21f6570da964fce4654b1976500dbe043f61778bce0008500078564638
SHA_windows=6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755
MOD_URL=${MOD_URL:-https://github.com/$REPO/releases/latest/download/SplitScreen.dll}
OS=${OS_NAME:-$(uname -s)}
MARK=BepInEx/.installed-by-splitscreen

GAME_DIR= UNINSTALL= FROM= OPTIONS=yes ASK=yes IN_TERMINAL=
ARGS=("$@")
while [ $# -gt 0 ]; do
  case $1 in
    --game-dir) GAME_DIR=${2:?--game-dir needs a folder}; shift ;;
    --uninstall) UNINSTALL=yes ;;
    --from) FROM=${2:?--from needs a file}; shift ;;
    --no-launch-options) OPTIONS= ;;
    --yes) ASK= ;;
    --in-terminal) IN_TERMINAL=yes ;; # set by the script itself, below
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown option $1"; usage; exit 1 ;;
  esac
  shift
done


say() { printf '%s\n' "$*"; }
die() { printf '\n%s\n' "$*" >&2; exit 1; }

TMP=$(mktemp -d "${TMPDIR:-/tmp}/splitscreen.XXXXXX") || die "Can't make a temporary folder."
trap 'rm -rf -- "$TMP"' EXIT

# Started from a file manager there is no terminal: nothing would be seen and nothing could be asked. Open one.
popup() {
  if command -v kdialog >/dev/null 2>&1; then kdialog --title "Split Screen installer" --msgbox "$1"
  elif command -v zenity >/dev/null 2>&1; then zenity --info --no-wrap --title "Split Screen installer" --text "$1"
  elif command -v xmessage >/dev/null 2>&1; then xmessage "$1"
  elif command -v notify-send >/dev/null 2>&1; then notify-send "Split Screen installer" "$1"
  fi 2>/dev/null
}
open_terminal() {
  local term run started="$TMP/started"
  run=(bash -c ': 2>/dev/null > "$0"; bash "$@"; echo; read -r -p "Press Enter to close this window." _; exit 0' "$started" "$HERE/install_linux.sh" --in-terminal ${ARGS[@]+"${ARGS[@]}"})
  for term in "${TERMINAL:-}" xdg-terminal-exec konsole gnome-terminal ptyxis kgx xfce4-terminal mate-terminal lxterminal tilix kitty alacritty foot wezterm x-terminal-emulator xterm; do
    [ -n "$term" ] && command -v "$term" >/dev/null 2>&1 || continue
    case ${term##*/} in
      xdg-terminal-exec|kitty|foot) "$term" "${run[@]}" ;;
      gnome-terminal|ptyxis) "$term" -- "${run[@]}" ;;
      xfce4-terminal|mate-terminal) "$term" -x "${run[@]}" ;;
      wezterm) "$term" start -- "${run[@]}" ;;
      lxterminal) "$term" -e "$(printf '%q ' "${run[@]}")" ;;
      *) "$term" -e "${run[@]}" ;;
    esac && return 0
    # Whatever it says on closing: once the script has run in it, no other terminal is opened.
    [ ! -e "$started" ] || return 0
  done
  return 1
}
if [ "$OS" != Darwin ] && [ -n "$ASK" ] && [ -z "$IN_TERMINAL" ] && [ ! -t 0 ] && [ ! -t 1 ] && [ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]; then
  open_terminal && exit 0
  popup "No terminal program was found. Open a terminal in this folder and run:  bash install_linux.sh"
  exit 1
fi
[ -t 0 ] || ASK=

# ---- finding the game --------------------------------------------------------------------

# Which build is in a folder: linux, macos, windows (run through Proton) or nothing.
build_of() {
  if [ "$OS" = Darwin ]; then
    for app in "$1"/*.app; do [ -d "$app/Contents" ] && { echo macos; return; }; done
  fi
  if [ -f "$1/$EXE_LINUX" ]; then echo linux
  elif [ -f "$1/$EXE_WIN" ]; then echo windows
  fi
}

steam_roots() {
  if [ "$OS" = Darwin ]; then
    printf '%s\n' "$HOME/Library/Application Support/Steam"
  else
    printf '%s\n' "$HOME/.steam/steam" "$HOME/.steam/root" "${XDG_DATA_HOME:-$HOME/.local/share}/Steam" \
      "$HOME/.var/app/com.valvesoftware.Steam/.local/share/Steam" "$HOME/.var/app/com.valvesoftware.Steam/data/Steam" \
      "$HOME/snap/steam/common/.local/share/Steam"
  fi
}

real() { (cd "$1" 2>/dev/null && pwd -P); }

# Every Steam installation, once.
steams() { steam_roots | while IFS= read -r r; do [ -d "$r/steamapps" ] && real "$r"; done | awk '!seen[$0]++'; }

# Every library of them.
libraries() {
  steams | while IFS= read -r root; do
    printf '%s\n' "$root"
    [ -f "$root/steamapps/libraryfolders.vdf" ] &&
      sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$root/steamapps/libraryfolders.vdf" | sed 's/\\\\/\\/g'
  done | while IFS= read -r l; do real "$l"; done | awk '!seen[$0]++'
}

find_games() {
  {
    libraries | while IFS= read -r lib; do
      m="$lib/steamapps/appmanifest_$APPID.acf"
      [ -f "$m" ] || continue
      dir=$(sed -n 's/^[[:space:]]*"installdir"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$m" | head -n 1)
      printf '%s\n' "$lib/steamapps/common/${dir:-$FOLDER}"
    done
    # Outside Steam (GOG).
    printf '%s\n' "$HOME/GOG Games/$FOLDER/game" "$HOME/GOG Games/$FOLDER" "$HOME/Games/$FOLDER/game" "$HOME/Games/$FOLDER"
  } | while IFS= read -r d; do
    [ -d "$d" ] && [ -n "$(build_of "$d")" ] && real "$d"
  done | awk '!seen[$0]++'
}

# The Steam library a game folder belongs to, or nothing.
library_of() {
  case $1 in */steamapps/common/*) printf '%s\n' "${1%/steamapps/common/*}" ;; esac
}

# ---- downloading -------------------------------------------------------------------------

get() { # url file
  if command -v curl >/dev/null 2>&1; then curl -fsSL --retry 3 --connect-timeout 20 -o "$2" "$1"
  elif command -v wget >/dev/null 2>&1; then wget -q -O "$2" "$1"
  else die "Neither curl nor wget is installed."; fi
}

sha256() {
  if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1" | cut -d' ' -f1
  else shasum -a 256 "$1" | cut -d' ' -f1; fi
}

unpack() { # zip folder
  if command -v unzip >/dev/null 2>&1; then unzip -oq "$1" -d "$2"
  elif command -v python3 >/dev/null 2>&1; then python3 -I -m zipfile -e "$1" "$2"
  elif command -v bsdtar >/dev/null 2>&1; then bsdtar -xf "$1" -C "$2"
  else die "Please install unzip."; fi
}

# The newest release; if that can't be had, the copy that came with this installer.
fetch_mod() {
  MOD="$TMP/SplitScreen.dll"
  if [ -n "$FROM" ]; then
    cp "$FROM" "$MOD" || die "Can't read $FROM"
    return
  fi
  say "Looking for the newest version of the mod..."
  if get "$MOD_URL" "$MOD" 2>/dev/null && [ -s "$MOD" ]; then say "Downloaded it."; return; fi
  if [ -f "$HERE/SplitScreen.dll" ]; then
    cp "$HERE/SplitScreen.dll" "$MOD"
    say "It can't be downloaded right now. Using the version that came with this installer."
    return
  fi
  die "The mod can't be downloaded. Check the internet connection, or download SplitScreen.dll yourself and run: bash install_linux.sh --from SplitScreen.dll"
}

install_bepinex() { # folder build
  if [ -f "$1/BepInEx/core/BepInEx.Unity.Mono.dll" ] || [ -f "$1/BepInEx/core/BepInEx.Core.dll" ]; then
    die "BepInEx 6 is installed in $1. This mod needs BepInEx 5: remove BepInEx 6 first."
  fi
  local zip kind sum loader
  case $2 in
    linux) kind=linux_x64; sum=$SHA_linux; loader=libdoorstop.so ;;
    macos) kind=macos_universal; sum=$SHA_macos; loader=libdoorstop.dylib ;;
    windows) kind=win_x64; sum=$SHA_windows; loader=winhttp.dll ;;
  esac
  if [ -f "$1/BepInEx/core/BepInEx.dll" ] && [ -f "$1/$loader" ]; then say "BepInEx is there already."; return; fi
  say "Downloading BepInEx $BEPINEX (the mod loader)..."
  zip="$TMP/bepinex-$kind.zip"
  [ -f "$zip" ] || get "$BEPINEX_URL/BepInEx_${kind}_$BEPINEX.zip" "$zip" || die "BepInEx can't be downloaded. Check the internet connection."
  [ "$(sha256 "$zip")" = "$sum" ] || die "The BepInEx download is damaged (wrong checksum). Run the installer again."
  # Only what was not there before is ours to remove later.
  local ours=; [ -d "$1/BepInEx" ] || ours=yes
  unpack "$zip" "$1" || die "Can't write to $1"
  [ -z "$ours" ] || : > "$1/$MARK"
}

# Unity 6 removes the loader's object when the first scene comes, unless it is hidden.
configure_bepinex() {
  local cfg="$1/BepInEx/config/BepInEx.cfg"
  mkdir -p "$1/BepInEx/config"
  if [ ! -f "$cfg" ]; then
    printf '[Chainloader]\n\nHideManagerGameObject = true\n' > "$cfg"
  elif grep -q '^HideManagerGameObject' "$cfg"; then
    sed 's/^HideManagerGameObject[[:space:]]*=.*/HideManagerGameObject = true/' "$cfg" > "$TMP/cfg" && cat "$TMP/cfg" > "$cfg"
  else
    printf '\n[Chainloader]\n\nHideManagerGameObject = true\n' >> "$cfg"
  fi
}

configure_script() { # folder build
  local run="$1/run_bepinex.sh" exe="$EXE_LINUX"
  [ -f "$run" ] || die "run_bepinex.sh is missing in $1. Delete the BepInEx folder there and run the installer again."
  if [ "$2" = macos ]; then
    for app in "$1"/*.app; do [ -d "$app/Contents" ] && { exe=${app##*/}; break; }; done
  fi
  sed "s/^executable_name=.*/executable_name=\"$exe\"/" "$run" > "$TMP/run" && cat "$TMP/run" > "$run"
  chmod +x "$run"
  [ "$2" != macos ] || xattr -dr com.apple.quarantine "$run" "$1/libdoorstop.dylib" "$1/BepInEx" 2>/dev/null || true
}

backup_saves() { # folder build
  local d lib
  case $2 in
    linux) d="${XDG_CONFIG_HOME:-$HOME/.config}/unity3d/Team Cherry/$SAVES" ;;
    macos) d="$HOME/Library/Application Support/unity.Team Cherry.$SAVES" ;;
    windows) lib=$(library_of "$1"); d="$lib/steamapps/compatdata/$APPID/pfx/drive_c/users/steamuser/AppData/LocalLow/Team Cherry/$SAVES" ;;
  esac
  [ -d "$d" ] || return 0
  [ -e "$d-before-split-screen" ] && return 0
  cp -R "$d" "$d-before-split-screen" && say "Your saves are backed up in: $d-before-split-screen"
}

# ---- Steam's launch options --------------------------------------------------------------

steam_running() {
  [ -n "${NO_STEAM_CHECK:-}" ] && return 1
  if [ "$OS" = Darwin ]; then pgrep -x steam_osx >/dev/null 2>&1; else pgrep -x steam >/dev/null 2>&1; fi
}

# Reads a localconfig.vdf and writes it with the game's LaunchOptions changed. MODE: set or remove.
# The new value is worked out from the old one, so that options people have set themselves stay.
edit_vdf() {
  awk '
    function unesc(s,   o,i,c) { o=""; for (i=1;i<=length(s);i++) { c=substr(s,i,1); if (c=="\\" && i<length(s)) { i++; c=substr(s,i,1) } o=o c } return o }
    function esc(s,   o,i,c) { o=""; for (i=1;i<=length(s);i++) { c=substr(s,i,1); if (c=="\\" || c=="\"") o=o "\\"; o=o c } return o }
    function swap(s,from,to,   p) { p=index(s,from); return p ? substr(s,1,p-1) to substr(s,p+length(from)) : s }
    function value(old,   mine,kind,r) {
      mine=ENVIRON["SS_PART"]; kind=ENVIRON["SS_KIND"]
      if (ENVIRON["SS_MODE"]=="remove") {
        r=swap(swap(old, mine " ", ""), mine, "")
        gsub(/^ +| +$/, "", r); if (r=="%command%") r=""
        return r
      }
      if (index(old, kind=="wine" ? "winhttp=n" : "run_bepinex.sh")) return old
      if (old=="") return mine " %command%"
      if (index(old,"%command%")) return kind=="wine" ? mine " " old : swap(old, "%command%", mine " %command%")
      return mine " %command% " old
    }
    function tabs(n,   s) { s=""; while (n-- > 0) s=s "\t"; return s }
    function line(v) { return tabs(depth) "\"LaunchOptions\"\t\t\"" esc(v) "\"" }
    function block(   n) { n=tabs(depth); print n "\"" ENVIRON["SS_APPID"] "\""; print n "{"; depth++; print line(value("")); depth--; print n "}" }
    BEGIN { depth=0; steam="userlocalconfigstore/software/valve/steam"; apps=steam "/apps"; app=apps "/" ENVIRON["SS_APPID"] }
    {
      raw=$0; t=$0; sub(/\r$/,"",t); gsub(/^[ \t]+|[ \t]+$/,"",t)
      if (t=="{") { depth++; path[depth]=(depth>1 ? path[depth-1] "/" : "") tolower(key); print raw; next }
      if (t=="}") {
        here=path[depth]
        if (here==app && !done) { print line(value("")); done=1 }
        if (here==apps && !done && ENVIRON["SS_MODE"]!="remove") { block(); done=1 }
        if (here==steam && !done && ENVIRON["SS_MODE"]!="remove") { print tabs(depth) "\"apps\""; print tabs(depth) "{"; depth++; block(); depth--; print tabs(depth) "}"; done=1 }
        depth--; print raw; next
      }
      if (t ~ /^"([^"\\]|\\.)*"$/) { key=substr(t,2,length(t)-2); print raw; next }
      if (depth>0 && path[depth]==app && match(t, /^"[Ll]aunch[Oo]ptions"[ \t]+"/)) {
        old=substr(t, RLENGTH+1, length(t)-RLENGTH-1)
        print line(value(unesc(old))); done=1; next
      }
      print raw
    }
    END { if (!done && ENVIRON["SS_MODE"]!="remove") exit 3 }
  ' "$1"
}

# The part that loads the mod, and how it has to be combined with the rest.
launch_part() { # folder build
  case $2 in
    linux) PART='./run_bepinex.sh' KIND=script ;;
    macos) PART="\"$1/run_bepinex.sh\"" KIND=script ;;
    windows) PART='WINEDLLOVERRIDES="winhttp=n,b"' KIND=wine ;;
  esac
}

by_hand() {
  say ""
  say "Set it yourself: in Steam, right click $NAME, Properties, and put this in Launch Options:"
  say ""
  say "    $PART %command%"
}

launch_options() { # folder build set|remove
  launch_part "$1" "$2"
  local lib file found= out
  lib=$(library_of "$1")
  if [ -z "$lib" ]; then
    [ "$3" = remove ] && return
    [ "$2" = windows ] && return
    say ""
    say "This copy isn't from Steam: start the game with \"$1/run_bepinex.sh\"."
    return
  fi
  if [ -z "$OPTIONS" ]; then [ "$3" = set ] && by_hand; return; fi
  while steam_running; do
    if [ -z "$ASK" ]; then
      say "Steam is running, which would undo changes to its settings."
      [ "$3" = set ] && { by_hand; say "Or close Steam and run the installer again."; FAILED=yes; }
      return
    fi
    say ""
    say "Please close Steam completely (Steam menu, Exit), then press Enter. Type s and Enter to skip."
    read -r answer || answer=s
    [ "$answer" = s ] && { [ "$3" = set ] && by_hand; return; }
    sleep 2
  done
  while IFS= read -r file; do
    [ -f "$file" ] || continue
    out="$TMP/localconfig.vdf"
    if SS_APPID=$APPID SS_PART=$PART SS_KIND=$KIND SS_MODE=$3 edit_vdf "$file" > "$out"; then
      found=yes
      cmp -s "$out" "$file" && continue
      cp "$file" "$file.before-split-screen"
      cat "$out" > "$file" || die "Can't write $file"
    fi
  done <<EOF
$(steams | while IFS= read -r r; do for f in "$r"/userdata/*/config/localconfig.vdf; do printf '%s\n' "$f"; done; done)
EOF
  if [ "$3" = set ]; then
    if [ -n "$found" ]; then say "Steam's launch options are set."; else by_hand; FAILED=yes; fi
  fi
}

# ---- install and uninstall ---------------------------------------------------------------

install_into() { # folder
  local build
  build=$(build_of "$1")
  say ""
  say "== $1 ($build version)"
  [ -w "$1" ] || die "You can't write to $1"
  backup_saves "$1" "$build"
  install_bepinex "$1" "$build"
  configure_bepinex "$1"
  [ "$build" = windows ] || configure_script "$1" "$build"
  mkdir -p "$1/BepInEx/plugins" && cp "$MOD" "$1/BepInEx/plugins/SplitScreen.dll" || die "Can't write to $1. Is the game still running?"
  say "The mod is installed."
  launch_options "$1" "$build" set
}

uninstall_from() { # folder
  local build others
  build=$(build_of "$1")
  say ""
  say "== $1"
  rm -f "$1/BepInEx/plugins/SplitScreen.dll" || die "Can't remove the mod. Is the game still running?"
  others=$(find "$1/BepInEx/plugins" -name '*.dll' 2>/dev/null | head -n 1)
  if [ -f "$1/$MARK" ] && [ -z "$others" ]; then
    launch_options "$1" "$build" remove
    rm -rf -- "$1/BepInEx"
    rm -f -- "$1/run_bepinex.sh" "$1/libdoorstop.so" "$1/libdoorstop.dylib" "$1/winhttp.dll" "$1/doorstop_config.ini" "$1/.doorstop_version" "$1/changelog.txt"
    say "Removed the mod and BepInEx."
  else
    say "Removed the mod. BepInEx stays: it was there before, or other mods use it."
  fi
}

FAILED=
say "Split Screen for $NAME"
if [ -n "$GAME_DIR" ]; then
  GAMES=$(real "$GAME_DIR")
  [ -n "$GAMES" ] && [ -n "$(build_of "$GAMES")" ] || die "$NAME is not in $GAME_DIR"
else
  GAMES=$(find_games)
  if [ -z "$GAMES" ] && [ -n "$ASK" ]; then
    say "$NAME wasn't found. Drag the game's folder into this window (in Steam: Manage, Browse local files) and press Enter:"
    read -r typed || typed=
    typed=${typed%% }
    typed=${typed#\'}; typed=${typed%\'}
    typed=$(printf '%s' "$typed" | sed 's/\\\(.\)/\1/g')
    GAMES=$(real "$typed")
    [ -n "$GAMES" ] && [ -n "$(build_of "$GAMES")" ] || die "$NAME is not in that folder."
  fi
  [ -n "$GAMES" ] || die "$NAME wasn't found. Run again with --game-dir followed by the game's folder."
fi

[ -n "$UNINSTALL" ] || fetch_mod
# Not a pipe: the loop may ask questions.
while IFS= read -r game <&3; do
  if [ -n "$UNINSTALL" ]; then uninstall_from "$game"; else install_into "$game"; fi
done 3<<EOF
$GAMES
EOF

say ""
if [ -n "$UNINSTALL" ]; then say "Done."
elif [ -n "$FAILED" ]; then say "Almost done: see the step above."; exit 2
else say "Done. Start the game from Steam as usual; another player presses Start on their controller to join."; fi
