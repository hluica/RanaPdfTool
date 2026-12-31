#!/usr/bin/env bash
# Verifies the contents and metadata of a packed RanaPdfTool .nupkg before it is released.
# Usage: scripts/verify-nupkg.sh <path-to-nupkg> [expected-version] [expected-commit]
set -euo pipefail

fail() {
  echo "::error::$*" >&2
  exit 1
}

package_path="${1:?usage: verify-nupkg.sh <path-to-nupkg> [expected-version] [expected-commit]}"
expected_version="${2:-}"
expected_commit="${3:-${GITHUB_SHA:-}}"

[ -f "$package_path" ] || fail "Package not found: $package_path"
command -v unzip >/dev/null 2>&1 || fail "unzip is required to verify the package."

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
unzip -q "$package_path" -d "$work"

nuspec="$work/RanaPdfTool.nuspec"
[ -f "$nuspec" ] || fail "RanaPdfTool.nuspec is missing from the package."

value() {
  sed -n "s:.*<$1[^>]*>\([^<]*\)</$1>.*:\1:p" "$nuspec" | head -n 1
}

id="$(value id)"
version="$(value version)"
authors="$(value authors)"
description="$(value description)"
project_url="$(value projectUrl)"
license="$(value license)"
readme="$(value readme)"

[ "$id" = "RanaPdfTool" ] || fail "Unexpected package id '$id'."
[ "$authors" = "hluica" ] || fail "Unexpected package authors '$authors'."
[ "$description" = "Merges JPEG/PNG images into a bookmarked PDF, resizes PDF pages, and extracts images from PDF files." ] || fail "Unexpected package description '$description'."
[ "$project_url" = "https://github.com/hluica/RanaPdfTool" ] || fail "Unexpected projectUrl '$project_url'."
[ "$license" = "AGPL-3.0-only" ] || fail "Unexpected package license '$license'."
[ "$readme" = "Readme.md" ] || fail "Unexpected package readme '$readme'."

grep -q '<repository [^>]*type="git"' "$nuspec" || fail "The nuspec is missing repository type='git'."
grep -q '<repository [^>]*url="https://github.com/hluica/RanaPdfTool.git"' "$nuspec" || fail "The nuspec is missing the repository URL."

commit="$(sed -n 's:.*<repository[^>]*commit="\([0-9a-f]*\)".*:\1:p' "$nuspec" | head -n 1)"
[ -n "$commit" ] || fail "The nuspec does not record a repository commit."
[[ "$commit" =~ ^[0-9a-f]{40}$ ]] || fail "The nuspec repository commit '$commit' is not a 40-character lowercase SHA."

if [ -n "$expected_version" ]; then
  [ "$version" = "$expected_version" ] || fail "Package version '$version' does not match expected version '$expected_version'."
fi
if [ -n "$expected_commit" ]; then
  [ "$commit" = "$expected_commit" ] || fail "Package repository commit '$commit' does not match expected commit '$expected_commit'."
fi

for required in LICENSE.txt Readme.md THIRD-PARTY-NOTICES.md; do
  [ -f "$work/$required" ] || fail "$required is missing from the package root."
done

settings="$work/tools/net10.0/any/DotnetToolSettings.xml"
[ -f "$settings" ] || fail "tools/net10.0/any/DotnetToolSettings.xml is missing; the package is not a dotnet tool."

deps="$work/tools/net10.0/any/RanaPdfTool.deps.json"
[ -f "$deps" ] || fail "tools/net10.0/any/RanaPdfTool.deps.json is missing."

for dependency in \
  'itext/9.8.0' \
  'itext.bouncy-castle-adapter/9.8.0' \
  'Microsoft.Extensions.DependencyInjection/10.0.14' \
  'Microsoft.IO.RecyclableMemoryStream/4.0.1' \
  'NaturalSort.Extension/4.4.1' \
  'SixLabors.ImageSharp/4.1.3' \
  'Spectre.Console/0.57.2' \
  'Spectre.Console.Cli/0.57.2' \
  'BouncyCastle.Cryptography/2.7.0'; do
  grep -qF "\"$dependency\"" "$deps" || fail "RanaPdfTool.deps.json is missing the expected dependency '$dependency'."
done

if grep -qF '"Newtonsoft.Json/' "$deps"; then
  fail "RanaPdfTool.deps.json still references Newtonsoft.Json, which is no longer a dependency of the tool."
fi

if find "$work" -name 'sixlabors.lic' -print -quit | grep -q .; then
  fail "sixlabors.lic must not be packed into the package."
fi

echo "Package $package_path verified: id=$id version=$version commit=$commit."
