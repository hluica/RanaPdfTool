#!/usr/bin/env bash
# Verifies that a release tag (for example v5.1.2) matches <Version> in RanaPdfTool.csproj.
# Usage: scripts/verify-release-tag.sh <tag>
set -euo pipefail

fail() {
  echo "::error::$*" >&2
  exit 1
}

tag="${1:-${GITHUB_REF_NAME:-}}"
[ -n "$tag" ] || fail "No tag was supplied. Pass it as the first argument or set GITHUB_REF_NAME."

case "$tag" in
  v*) ;;
  *) fail "Release tag '$tag' must start with the lowercase letter 'v'." ;;
esac

[ -f RanaPdfTool.csproj ] || fail "RanaPdfTool.csproj was not found in the current directory."

version="$(grep -o '<Version>[^<]*</Version>' RanaPdfTool.csproj | head -n 1 | sed -e 's:<Version>::' -e 's:</Version>::' | tr -d '[:space:]')"
[ -n "$version" ] || fail "Could not read <Version> from RanaPdfTool.csproj."

if [ "$tag" != "v$version" ]; then
  fail "Release tag '$tag' does not match project Version '$version' (expected tag 'v$version')."
fi

echo "Release tag '$tag' matches project Version '$version'."

if [ -n "${GITHUB_OUTPUT:-}" ]; then
  echo "version=$version" >> "$GITHUB_OUTPUT"
fi
