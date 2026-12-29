#!/usr/bin/env bash
set -euo pipefail

# Packs the Nexus Mods download: the plugin in the folder Dalamud expects, ready to copy into
# installedPlugins, and the instructions. No scripts: Nexus quarantines them.
# Needs the plugin ZIP of package-plugin.sh in the working directory.

if [[ $# -ne 1 ]]; then
  echo "Usage: $0 <version>" >&2
  exit 2
fi

name="FFXIVSpanishTranslationManager"
repository="https://raw.githubusercontent.com/JadeArkadian/FFXIV-Spanish-Patcher/main/dalamud/pluginmaster.json"
folder="$(mktemp -d)"
trap 'rm -rf "$folder"' EXIT

plugin="$folder/$name/$1.0"
mkdir -p "$plugin"
python3 -m zipfile -e "$name-$1.zip" "$plugin"
# Dalamud loads the plugin only when its manifest names a repository the user has added.
jq --arg version "$1.0" --arg url "$repository" \
  'if .AssemblyVersion == $version then .InstalledFromUrl = $url else error("Unexpected version") end' \
  "$plugin/$name.json" > "$folder/manifest"
mv "$folder/manifest" "$plugin/$name.json"
cp dalamud/nexus/LEEME.txt "$folder"
python3 -m zipfile -c "FFXIV-en-Espanol-$1.zip" "$folder"/*
