#!/usr/bin/env bash
set -euo pipefail

# Compares the Dalamud pinned in setup-dalamud.sh with what the release track publishes now. It
# reads one small version file and runs nothing it downloads.
#
# A new API level (the first number) fails: Dalamud stops loading plugins built for the previous
# one, so users would lose the translation until the plugin moves to the new Dalamud.NET.Sdk and
# the pin follows. A newer build of the same API level only warns.

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
pinned="$(sed -n 's/^DALAMUD_VERSION="\(.*\)"$/\1/p' "$script_dir/setup-dalamud.sh")"
if [[ -z "$pinned" ]]; then
  echo "::error::No se encontró DALAMUD_VERSION en setup-dalamud.sh."
  exit 1
fi

if ! published="$(curl -fsSL --retry 3 https://goatcorp.github.io/dalamud-distrib/version | jq -er '.AssemblyVersion')"; then
  echo "::warning::No se pudo leer la versión publicada de Dalamud; se sigue con la $pinned fijada."
  exit 0
fi

if [[ "${published%%.*}" != "${pinned%%.*}" ]]; then
  echo "::error::Dalamud publica ya la API ${published%%.*} ($published) y el plugin se compila contra la ${pinned%%.*} ($pinned). Actualiza Dalamud.NET.Sdk y DalamudApiLevel, y mueve el pin de setup-dalamud.sh."
  exit 1
fi

if [[ "$published" != "$pinned" ]]; then
  echo "::warning::Dalamud publica la $published y el pin está en la $pinned. Conviene moverlo (instrucciones en setup-dalamud.sh)."
else
  echo "Dalamud fijado en $pinned, igual que el publicado."
fi
