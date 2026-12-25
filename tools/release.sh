#!/usr/bin/env bash
# Publishes the version in SplitScreen/Plugin.cs as a GitHub release. The installer and the Janus handler take the
# mod from the newest one, so raise the version for every change that should reach people.
set -eu
cd "$(dirname "${BASH_SOURCE[0]}")/.."
v=$(sed -n 's/.*"Split Screen", "\(.*\)").*/\1/p' SplitScreen/Plugin.cs); [ -n "$v" ]
[ -z "$(git status --porcelain)" ] || { echo "Commit first."; exit 1; }
git push
tools/package.sh
gh release create "v$v" dist/SplitScreen.dll dist/*.zip --target "$(git rev-parse HEAD)" --title "$v" --notes "${1:-Version $v}"
