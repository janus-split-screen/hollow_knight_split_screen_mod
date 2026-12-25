#!/bin/bash
# macOS: double click this file.
cd "$(dirname "$0")" || exit 1
bash ./install_linux.sh "$@"
result=$?
[ $# -gt 0 ] || { echo; read -r -p "Press Enter to close this window."; }
exit $result
