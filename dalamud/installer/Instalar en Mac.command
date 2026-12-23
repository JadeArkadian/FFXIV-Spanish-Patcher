#!/bin/bash
here="$(cd "$(dirname "$0")" && pwd)/files"
# The installer keeps the crystal still while the rest scrolls: leave the terminal as it was.
[[ -n "${FFXIVES_QUIET:-}" ]] || trap "printf '\0337\033[r\0338'" EXIT
osascript -l JavaScript "$here/install.js" "$here" "$(tput lines 2> /dev/null)"
