#!/usr/bin/env bash
# Prints the CHANGELOG.md section of one version, for its GitHub Release: release-notes.sh 0.10.0
# GitHub shows every line break in release notes, so the changelog's wrapped lines are joined again.
# Fails when the version has no section, or an empty one.
set -euo pipefail

version="${1:?Usage: release-notes.sh <version>}"
changelog="$(dirname "$0")/../../CHANGELOG.md"

notes=$(awk -v heading="## $version" '
  function flush() { if (text != "") print text; text = "" }
  { sub(/\r$/, "") }
  /^## / { if (found) exit; if ($0 == heading) found = 1; next }
  !found { next }
  /^```/ { flush(); print; code = !code; next }
  code { print; next }
  /^[[:space:]]*$/ { flush(); print ""; next }
  /^#/ { flush(); print; next }
  /^[[:space:]]*([-*]|[0-9]+\.) / || /^\|/ { flush(); text = $0; next }
  { line = $0; if (text != "") { sub(/^[[:space:]]+/, "", line); text = text " " line } else text = line }
  END { flush() }
' "$changelog" | sed '/./,$!d')

if [ -z "$notes" ]; then
  echo "CHANGELOG.md has no notes under \"## $version\"" >&2
  exit 1
fi

printf '%s\n' "$notes"
