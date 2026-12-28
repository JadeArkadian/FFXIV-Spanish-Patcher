#!/usr/bin/env bash
files="$(cd "$(dirname "$0")" && pwd)/files"

# Opened from a file manager there may be no terminal to draw on: open one.
if [[ ! -t 1 && -z "${FFXIVES_QUIET:-}" && -z "${FFXIVES_TERMINAL:-}" ]]; then
  export FFXIVES_TERMINAL=1
  for terminal in "konsole -e" "ptyxis --" "gnome-terminal --" "kgx -e" "xfce4-terminal -x" "alacritty -e" "kitty" "foot" "xterm -e"; do
    read -ra command <<< "$terminal"
    if command -v "${command[0]}" > /dev/null; then exec "${command[@]}" bash "$files/../$(basename "$0")"; fi
  done
fi

if ! command -v python3 > /dev/null; then
  sed -n 's/^python=//p' "$files/messages.txt"
  read -r
  exit 1
fi
exec python3 "$files/install.py"
