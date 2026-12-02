#!/usr/bin/env bash
# B15: runs Gitleaks over the git history reachable from HEAD of a repository, and fails loudly when the scan itself
# could not run properly. Used by the "Secret scan" CI job for the real scan and for its self-tests.
#
# Usage: gitleaks-scan.sh <repo> <config> <ignore-file or ""> <report.json> <log>
# Exit codes: 0 no findings, 1 findings (in the redacted report), 2 the scan could not be trusted (git or Gitleaks
# failed). Gitleaks itself exits 0 ("no leaks found") when `git log` fails part-way, so this script checks git first
# and also fails on any ERR/FTL line in the Gitleaks log.
# Prints "commits=<n>" on success (0 or 1). Values are always redacted (--redact=100).
#
# GITLEAKS_SCAN_SKIP_GIT_CHECKS=1 skips the two git checks. Only the self-test sets it, to prove the ERR check works.

set -uo pipefail

if [ $# -ne 5 ]; then
  echo "::error title=Secret scan error::Usage: gitleaks-scan.sh <repo> <config> <ignore-file or \"\"> <report.json> <log>"
  exit 2
fi

repo="$1"
config="$2"
ignore="$3"
report="$4"
log="$5"

scan_error() {
  local message="$1"
  message=${message//'%'/'%25'}
  message=${message//$'\r'/}
  message=${message//$'\n'/'%0A'}
  echo "::error title=Secret scan could not run::$message"
  exit 2
}

excerpt() {
  sed -E 's/\x1b\[[0-9;]*[A-Za-z]//g' "$1" 2> /dev/null | tail -n 5
}

rm -f "$report"
commits=""
if [ "${GITLEAKS_SCAN_SKIP_GIT_CHECKS:-}" != "1" ]; then
  if ! commits=$(git -C "$repo" rev-list --count HEAD 2> "$log.git"); then
    scan_error "git rev-list failed, so the history cannot be scanned: $(excerpt "$log.git")"
  fi
  if ! [[ "$commits" =~ ^[1-9][0-9]*$ ]]; then
    scan_error "git rev-list returned '$commits' instead of a commit count."
  fi
  # The same history Gitleaks reads. Any git error here means part of the history would be skipped.
  if ! git -C "$repo" log -p -U0 --full-history HEAD > /dev/null 2> "$log.git"; then
    scan_error "git log failed, so part of the history would not be scanned: $(excerpt "$log.git")"
  fi
fi

args=(git "$repo" --log-opts="--full-history HEAD" --config "$config" --redact=100 --no-banner --verbose
  --exit-code 1 --report-format json --report-path "$report")
if [ -n "$ignore" ]; then
  args+=(--gitleaks-ignore-path "$ignore")
fi

gitleaks "${args[@]}" > "$log" 2>&1
status=$?

# Gitleaks logs git failures as ERR but may still say "no leaks found" and exit 0.
if sed -E 's/\x1b\[[0-9;]*[A-Za-z]//g' "$log" | grep -qE '^[0-9]{1,2}:[0-9]{2}[AP]M (ERR|FTL) '; then
  scan_error "Gitleaks logged an error (exit $status): $(sed -E 's/\x1b\[[0-9;]*[A-Za-z]//g' "$log" | grep -E '^[0-9]{1,2}:[0-9]{2}[AP]M (ERR|FTL) ' | head -n 3)"
fi
if [ $status -ne 0 ] && [ $status -ne 1 ]; then
  scan_error "Gitleaks exited with $status: $(excerpt "$log")"
fi
if ! jq -e 'type == "array"' "$report" > /dev/null 2>&1; then
  scan_error "Gitleaks wrote no readable report (exit $status): $(excerpt "$log")"
fi
if [ $status -eq 1 ] && [ "$(jq 'length' "$report")" -lt 1 ]; then
  scan_error "Gitleaks exited 1 but the report has no findings: $(excerpt "$log")"
fi

echo "commits=${commits:-unknown}"
exit $status
