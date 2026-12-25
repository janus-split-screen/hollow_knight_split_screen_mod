#!/usr/bin/env bash
# Compiles a C# snippet (a file with a static Run()) against the game and the mod, and runs it in
# the running test game. Usage: [IN_JANUS=1] snippet.sh file.cs [timeout in seconds]
set -eu
HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); . "$HERE/env.sh"
OUT=$(mktemp -d "${TMPDIR:-/tmp}/hkss.XXXXXX"); trap 'rm -rf -- "$OUT"' EXIT
REF=$HOME/.nuget/packages/microsoft.netframework.referenceassemblies.net472/1.0.3/build/.NETFramework/v4.7.2
M="$DEV/game/hollow_knight_Data/Managed"
args=(-nologo -target:library -unsafe -langversion:latest -nostdlib -noconfig -nowarn:CS0436,CS1701,CS1702,CS0162,CS0168,CS0219 "-out:$OUT/s$RANDOM$RANDOM.dll")
for a in mscorlib System System.Core; do args+=("-r:$REF/$a.dll"); done
args+=("-r:$M/netstandard.dll")
for f in "$M"/UnityEngine*.dll "$M"/TeamCherry*.dll "$M/Assembly-CSharp-firstpass.dll" "$M/Unity.TextMeshPro.dll" "$M/Unity.InputSystem.dll" "$DEV/game/BepInEx/core/0Harmony.dll" "$DEV/game/BepInEx/core/BepInEx.dll"; do args+=("-r:$f"); done
for f in "$HERE"/../Harness/obj/Release/PublicizedAssemblies/*/*.dll "$DEV"/game/BepInEx/plugins/*.dll; do args+=("-r:$f"); done
"$DOTNET_ROOT/dotnet" "$(ls -d "$DOTNET_ROOT"/sdk/*/Roslyn/bincore/csc.dll | tail -1)" "${args[@]}" "$1" "$HERE/unsafe.cs"
dll=$(ls "$OUT"/*.dll)
if [ -n "${IN_JANUS:-}" ]; then # in the game of janus-session.sh, which has a network of its own
  mv "$dll" "$DEV/"; dll=$DEV/$(basename "$dll"); rm -f "$DEV/janus-answer"
  echo "snippet $dll ${2:-60}" > "$DEV/janus-command.new"; mv "$DEV/janus-command.new" "$DEV/janus-command"
  for _ in $(seq $((${2:-60} * 10 + 50))); do [ -e "$DEV/janus-answer" ] && break; sleep 0.1; done
  cat "$DEV/janus-answer"; rm -f "$dll"
else python3 -I "$HERE/send.py" "Z:$dll" "${2:-60}"; fi
