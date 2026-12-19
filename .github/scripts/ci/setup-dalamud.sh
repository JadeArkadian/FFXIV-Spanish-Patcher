#!/usr/bin/env bash
set -euo pipefail

# The plugin projects compile against Dalamud's own assemblies, which Dalamud.NET.Sdk reads from
# DALAMUD_HOME. They are a build-time reference only and are never redistributed.
#
# The distribution is pinned, not floating: the plugin tests load this Dalamud.dll, so whatever the
# archive holds runs inside CI and inside the release. It comes from one fixed commit of
# goatcorp/dalamud-distrib and must match the git blob hash GitHub reports for it there (git's
# SHA-1 with collision detection), so a later push to that repository changes nothing here.
# check-dalamud-pin.sh is what notices when the release track moves on.
#
# To move the pin, take the commit that promoted the new release and read the rest from GitHub,
# without downloading anything:
#   gh api "repos/goatcorp/dalamud-distrib/commits?path=latest.zip&per_page=1" --jq '.[0].sha'
#   gh api "repos/goatcorp/dalamud-distrib/contents/latest.zip?ref=<commit>" --jq '.sha, .size'
#   gh api "repos/goatcorp/dalamud-distrib/contents/version?ref=<commit>" --jq '.content' | base64 -d
# Then keep Lumina in vendor/XivSpanish.GameData/XivSpanish.GameData.csproj at most at the version
# that Dalamud bundles; PluginPackageTests fails otherwise.

DALAMUD_VERSION="15.0.4.2"
DALAMUD_DISTRIB_COMMIT="a30a47dbb11dbab750bacf8d9a647801d1b9efad"
DALAMUD_ZIP_BLOB="bb7a2c5f52625b0e9c112064bad25fe7552daa06"
DALAMUD_ZIP_SIZE="50088429"

: "${RUNNER_TEMP:?RUNNER_TEMP is required}"
: "${GITHUB_ENV:?GITHUB_ENV is required}"

archive="$RUNNER_TEMP/dalamud.zip"
dalamud="$RUNNER_TEMP/dalamud"
curl -fsSL --retry 3 -o "$archive" \
  "https://raw.githubusercontent.com/goatcorp/dalamud-distrib/$DALAMUD_DISTRIB_COMMIT/latest.zip"

# Checked before anything is extracted. --stdin hashes the bytes as they are, with no filters.
size="$(wc -c < "$archive" | tr -d '[:space:]')"
blob="$(git hash-object --stdin < "$archive")"
if [[ "$size" != "$DALAMUD_ZIP_SIZE" || "$blob" != "$DALAMUD_ZIP_BLOB" ]]; then
  echo "::error::La distribución de Dalamud descargada no es la $DALAMUD_VERSION fijada: blob $blob y $size bytes; se esperaba $DALAMUD_ZIP_BLOB y $DALAMUD_ZIP_SIZE."
  exit 1
fi

mkdir -p "$dalamud"
unzip -q "$archive" -d "$dalamud"
test -f "$dalamud/Dalamud.dll"
echo "DALAMUD_HOME=$dalamud" >> "$GITHUB_ENV"
