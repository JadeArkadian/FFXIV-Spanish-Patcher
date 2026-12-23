#!/usr/bin/env bash
set -euo pipefail

# Packs the Nexus Mods download: the installers of dalamud/installer with this release's plugin ZIP
# inside, byte for byte. Run it after package-plugin.sh.

if [[ $# -ne 1 ]]; then
  echo "Usage: $0 <version>" >&2
  exit 2
fi

plugin="FFXIVSpanishTranslationManager-$1.zip"
folder="$(mktemp -d)"
trap 'rm -rf "$folder"' EXIT

cp -R dalamud/installer/. "$folder"
cp "$plugin" "$folder/files/"
# Python's packer keeps the executable permissions the Mac and Linux scripts need.
python3 -m zipfile -c "FFXIV-en-Espanol-$1-installer.zip" "$folder"/*
