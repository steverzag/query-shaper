#!/usr/bin/env bash
# Checks that a release tag can be released from the checked-out commit, and writes what the release needs.
#
#   check-release.sh <tag> <output folder>
#
# Two lines are released (decision 117): queryshaper-v* is the core, queryshaper-entityframeworkcore-v* is the EF base,
# the provider packages and the test kit, all at one version. Writes release-notes.md to the output folder, and
# version, title, projects and core-version (the core an EF release needs on nuget.org) to $GITHUB_OUTPUT.
set -euo pipefail

tag="$1"
out="$2"
repository_url="https://github.com/steverzag/query-shaper"
core="Steverzag.QueryShaper"
ef="Steverzag.QueryShaper.EntityFrameworkCore"

fail() { echo "::error::$1"; exit 1; }
property() { dotnet msbuild "src/$1" -getProperty:"$2" -p:Configuration=Release | tr -d '\r'; }

core_version=""
case "$tag" in
  queryshaper-entityframeworkcore-v*)
    version="${tag#queryshaper-entityframeworkcore-v}"
    title="QueryShaper EF Core packages $version"
    projects="$ef"
    for folder in src/"$ef".*/; do projects="$projects $(basename "$folder")"; done
    ;;
  queryshaper-v*)
    version="${tag#queryshaper-v}"
    title="QueryShaper $version"
    projects="$core"
    ;;
  *) fail "Tag $tag is of no release line: queryshaper-v<version> or queryshaper-entityframeworkcore-v<version>." ;;
esac

mkdir -p "$out"
notes="$out/release-notes.md"
: > "$notes"

for project in $projects; do
  package_version="$(property "$project" PackageVersion)"
  [ "$version" = "$package_version" ] ||
    fail "Tag $tag is version $version, but $project packs as $package_version (src/Directory.Build.props)."

  changelog="src/$project/CHANGELOG.md"
  grep -Eq "^## \[${version//./\\.}\] - [0-9]{4}-[0-9]{2}-[0-9]{2}"$'\r'"?$" "$changelog" ||
    fail "$changelog has no dated entry '## [$version] - YYYY-MM-DD'."

  # One package's entry is the notes; the family's are one after another, each under its package's name.
  if [ "$projects" != "$project" ]; then printf '## %s\n' "$project" >> "$notes"; fi
  awk -v header="## [$version]" '
    index($0, "## [") == 1 { if (found) exit; if (index($0, header) == 1) { found = 1; next } }
    found { print }
  ' "$changelog" | tr -d '\r' | sed "s#](\.\./\.\./#]($repository_url/blob/$tag/#g" >> "$notes"
done

# The EF packages compile against the core in this repository but declare a released version of it (decision 032.7), so
# the core's code must be the code that was released: anything newer would be missing for whoever installs them.
if [ "$projects" != "$core" ]; then
  core_version="$(property "$ef" PinnedMinVersion)"
  core_tag="queryshaper-v$core_version"
  git rev-parse --quiet --verify "refs/tags/$core_tag" > /dev/null ||
    fail "$ef needs $core $core_version, and there is no tag $core_tag. Release the core first."
  git diff --quiet "$core_tag" HEAD -- "src/$core/*.cs" "src/$core/*.csproj" ||
    fail "$core has changed since $core_tag. Release the core first, then raise PinnedMinVersion in $ef."
fi

{
  echo "version=$version"
  echo "title=$title"
  echo "projects=$projects"
  echo "core-version=$core_version"
} >> "${GITHUB_OUTPUT:-/dev/stdout}"
