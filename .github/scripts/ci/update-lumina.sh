#!/usr/bin/env bash
set -euo pipefail

# Opens a pull request when Dalamud ships other versions of Lumina than this repository uses. Run
# it from a clean checkout of the default branch, with GH_TOKEN and DALAMUD_HOME set.

: "${DALAMUD_HOME:?DALAMUD_HOME is required}"

project="src/XivSpanish.GameData/XivSpanish.GameData.csproj"
branch="dalamud"
summary=""

for package in Lumina Lumina.Excel; do
  shipped="$(jq -r --arg name "$package/" \
    '.libraries | keys[] | select(startswith($name)) | ltrimstr($name)' "$DALAMUD_HOME/Dalamud.deps.json")"
  ours="$(sed -nE "s/.*Include=\"$package\" Version=\"([^\"]+)\".*/\1/p" "$project")"
  if [[ ! "$shipped" =~ ^[0-9][0-9A-Za-z.-]*$ || -z "$ours" ]]; then
    echo "::error::Could not read the version of $package (Dalamud: '$shipped', here: '$ours')."
    exit 1
  fi
  if [[ "$shipped" == "$ours" ]]; then
    echo "$package $ours is the version Dalamud ships."
    continue
  fi

  # Dalamud can ship a build that was never published.
  published="$(curl -fsS --retry 3 "https://api.nuget.org/v3-flatcontainer/${package,,}/index.json")"
  if ! jq -e --arg version "$shipped" '.versions | index($version)' <<< "$published" > /dev/null; then
    echo "Dalamud ships $package $shipped, which is not on NuGet; keeping $ours."
    continue
  fi

  sed -i -E "s/(Include=\"$package\" Version=\")[^\"]+/\1$shipped/" "$project"
  branch+="/${package,,}-$shipped"
  summary+="${summary:+, }$package from $ours to $shipped"
done

if [[ -z "$summary" ]]; then
  exit 0
fi

# A pull request that was closed without merging is not opened again, as with Dependabot.
if [[ "$(gh pr list --state all --head "$branch" --json number --jq length)" != 0 ]]; then
  echo "There is already a pull request for $branch."
  exit 0
fi

title="Bump $summary to match Dalamud"
git switch -c "$branch"
git -c user.name="github-actions[bot]" \
  -c user.email="41898282+github-actions[bot]@users.noreply.github.com" \
  commit -m "$title" -- "$project"
# Forced: an earlier run may have pushed the branch and failed to open the pull request.
git push --force origin "$branch"
gh pr create --head "$branch" --title "$title" --label dependencies --assignee "$GITHUB_REPOSITORY_OWNER" \
  --body "Dalamud now ships these versions. Set them in FFXIV-Spanish too: \`XivSpanish.GameData.csproj\` and \`XivSpanish.Extractor.csproj\`."
# GitHub does not start CI on a pull request opened with the workflow token.
gh workflow run ci.yml --ref "$branch"
