#!/usr/bin/env bash
# Checks the expiry date of the Six Labors community license key used by Release builds.
# The key is read from sixlabors.lic (ExpiryDateUtc=...), and is never printed.
# Usage: scripts/check-sixlabors-license.sh [path-to-sixlabors.lic]
set -euo pipefail

license_file="${1:-sixlabors.lic}"
warn_days=180

fail() {
  echo "::error::$*" >&2
  exit 1
}

[ -f "$license_file" ] || fail "Six Labors license file not found: $license_file"

raw="$(tr -d '\r\n' < "$license_file")"
expiry="$(printf '%s' "$raw" | sed -n 's/.*ExpiryDateUtc=\([^;]*\).*/\1/p')"
[ -n "$expiry" ] || fail "Could not parse ExpiryDateUtc from $license_file."

# Normalize the timestamp to seconds precision. GNU date and BSD/macOS date parse it differently.
if [[ "$expiry" =~ ^([0-9]{4})-([0-9]{2})-([0-9]{2})T([0-9]{2}):([0-9]{2}):([0-9]{2})(\.[0-9]+)?Z$ ]]; then
  normalized="${BASH_REMATCH[1]}-${BASH_REMATCH[2]}-${BASH_REMATCH[3]}T${BASH_REMATCH[4]}:${BASH_REMATCH[5]}:${BASH_REMATCH[6]}Z"
else
  fail "ExpiryDateUtc in $license_file is not a valid UTC timestamp: $expiry"
fi

to_epoch() {
  # GNU date (Linux, Git Bash) first, then BSD date (macOS).
  date -u -d "$1" +%s 2>/dev/null || date -u -j -f "%Y-%m-%dT%H:%M:%SZ" "$1" +%s 2>/dev/null
}

expires_at="$(to_epoch "$normalized" || true)"
[ -n "$expires_at" ] || fail "Could not convert ExpiryDateUtc '$expiry' to a timestamp on this platform."

now="$(date -u +%s)"
if [ "$expires_at" -le "$now" ]; then
  fail "Six Labors license expired on $expiry (UTC). Renew sixlabors.lic before releasing."
fi

remaining_days=$(( (expires_at - now) / 86400 ))
if [ "$remaining_days" -lt "$warn_days" ]; then
  echo "::warning::Six Labors license expires on $expiry (UTC), in $remaining_days days (less than $warn_days days)."
else
  echo "Six Labors license is valid until $expiry (UTC); $remaining_days days remaining."
fi
