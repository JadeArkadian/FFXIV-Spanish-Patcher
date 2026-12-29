#!/usr/bin/env bash
set -euo pipefail

# Packs the installers of dalamud/installer with this release's plugin files unpacked in a folder.
# Run it after package-plugin.sh.

if [[ $# -ne 1 ]]; then
  echo "Usage: $0 <version>" >&2
  exit 2
fi

plugin="FFXIVSpanishTranslationManager-$1.zip"
folder="$(mktemp -d)"
trap 'rm -rf "$folder"' EXIT

cp -R dalamud/installer/. "$folder"
python3 -m zipfile -e "$plugin" "$folder/files/FFXIVSpanishTranslationManager"
# Python's packer keeps the executable permissions the Mac and Linux scripts need.
python3 -m zipfile -c "FFXIV-en-Espanol-$1-installer.zip" "$folder"/*
