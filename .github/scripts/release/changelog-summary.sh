#!/usr/bin/env bash
set -euo pipefail

# Prints the summary of one version from CHANGELOG.md: the text between its "## vX.Y.Z" heading and
# the next heading. Fails if there is none. Dalamud shows it to users before they update.

if [[ $# -ne 1 ]]; then
  echo "Usage: $0 <tag>" >&2
  exit 2
fi

summary="$(awk -v heading="## $1" '/^##/ { inside = ($0 == heading); next } inside' CHANGELOG.md | sed '/./,$!d')"
if [[ -z "$summary" ]]; then
  echo "::error::CHANGELOG.md needs a short summary right below '## $1', before its first section." >&2
  exit 1
fi

echo "$summary"
