#!/usr/bin/env bash
# Builds the mod and the harness and puts them into the dev copy.
set -eu
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"
for p in "$@"; do
  "$DOTNET_ROOT/dotnet" build "$HERE/../$p" -c Release -o "$HERE/../$p/bin" -v q --nologo -clp:NoSummary
  mkdir -p "$DEV/game/BepInEx/plugins"
  cp "$HERE/../$p"/bin/SplitScreen*.dll "$DEV/game/BepInEx/plugins/"
done
