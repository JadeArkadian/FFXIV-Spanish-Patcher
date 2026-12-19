#!/usr/bin/env bash
set -euo pipefail

: "${GITHUB_REF_NAME:?GITHUB_REF_NAME is required}"
: "${GITHUB_OUTPUT:?GITHUB_OUTPUT is required}"
: "${GITHUB_SHA:?GITHUB_SHA is required}"
: "${DEFAULT_BRANCH:?DEFAULT_BRANCH is required}"

tag="$GITHUB_REF_NAME"
if [[ ! "$tag" =~ ^v(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})$ ]]; then
  echo "::error::Release tags must match vX.Y.Z, with each number from 0 to 999."
  exit 1
fi

# Only a commit the default branch already holds is released. A tag on any other commit would
# publish binaries nobody reviewed and then point the Dalamud repository file, which lives on the
# default branch, at them. Needs a checkout with the default branch fetched (fetch-depth: 0).
if ! git rev-parse --verify --quiet "refs/remotes/origin/$DEFAULT_BRANCH" > /dev/null; then
  echo "::error::No se encontró origin/$DEFAULT_BRANCH en el checkout; hace falta fetch-depth: 0."
  exit 1
fi

commit="$(git rev-parse --verify "$GITHUB_SHA^{commit}")"
if ! git merge-base --is-ancestor "$commit" "refs/remotes/origin/$DEFAULT_BRANCH"; then
  echo "::error::El tag $tag apunta a $commit, que no está en $DEFAULT_BRANCH. Fusiona primero y etiqueta un commit de $DEFAULT_BRANCH."
  exit 1
fi

echo "tag=$tag" >> "$GITHUB_OUTPUT"
echo "version=${tag#v}" >> "$GITHUB_OUTPUT"
