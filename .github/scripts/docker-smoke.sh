#!/usr/bin/env bash
# B14 Docker smoke test, run by the "Docker build and smoke test" CI job from the repository root once
# `docker compose up -d --wait` has started the stack with a CI-generated .env.
#
# Usage: docker-smoke.sh <smoke|after-recreate|refusals|tools>
#   smoke           S1-S9: pages, health, sign-in, a 15 MB document through the web app, the 15 MB + 1 byte refusal,
#                   and an organisation logo. B15: the download and the logo carry Content-Security-Policy: sandbox. Saves what later modes need in $RUNNER_TEMP/docker-smoke.
#   after-recreate  S10-S11: after the API container is recreated, the document and the logo are still there.
#   refusals        S12: the API refuses to start with an example key, a short key and a known admin password.
#   tools           S12: Mongo Express (tools profile) asks for a password.
#
# It never prints a secret: values come from .env (masked by the workflow), request bodies with passwords are written
# to files, and the access token is masked before it is saved. Every failure is one ::error annotation.

set -uo pipefail

MODE="${1:-}"
WEB="http://127.0.0.1:3000"
API="http://127.0.0.1:5246"
WORK="${RUNNER_TEMP:-/tmp}/docker-smoke"
mkdir -p "$WORK"

STATUS=""

env_value() {
  grep -E "^$1=" .env | head -n 1 | cut -d= -f2- | sed -E 's/^"(.*)"$/\1/'
}

fail() {
  local message="$2"
  message=${message//'%'/'%25'}
  message=${message//$'\r'/'%0D'}
  message=${message//$'\n'/'%0A'}
  echo "::error title=Docker smoke: $1::$message"
  exit 1
}

PASSED=()

pass() {
  echo "PASS: $1"
  PASSED+=("$1")
}

# One notice per mode with every passed check, so the check run shows what was proved without opening the logs.
summary() {
  local message
  message=$(printf '%s\n' "${PASSED[@]}")
  message=${message//'%'/'%25'}
  message=${message//$'\n'/'%0A'}
  echo "::notice title=Docker smoke ($MODE): ${#PASSED[@]} checks passed::$message"
}

# http METHOD URL [curl arguments...]: sets STATUS; the body is in $WORK/body and the response headers in $WORK/headers.
http() {
  local method="$1" url="$2"
  shift 2
  : > "$WORK/headers"
  if ! STATUS=$(curl -sS -o "$WORK/body" -D "$WORK/headers" -w '%{http_code}' -X "$method" "$url" "$@" 2> "$WORK/curl.err"); then
    STATUS="no response ($(tr -d '\n' < "$WORK/curl.err"))"
  fi
}

body_excerpt() {
  head -c 600 "$WORK/body" 2> /dev/null | tr -d '\000'
}

expect_status() {
  [ "$STATUS" = "$2" ] || fail "$1" "Expected HTTP $2, got $STATUS. Body: $(body_excerpt)"
}

# Retries a GET a few times: right after a container is recreated, the web app's first forwarded request can fail.
get_with_retry() {
  local name="$1" url="$2" expected="$3"
  shift 3
  for attempt in 1 2 3 4 5 6; do
    http GET "$url" "$@"
    [ "$STATUS" = "$expected" ] && return 0
    sleep 3
  done
  fail "$name" "Expected HTTP $expected after 6 attempts, got $STATUS. Body: $(body_excerpt)"
}

# B15: the last response (through the web app) has exactly one Content-Security-Policy header, "sandbox", and nosniff.
expect_sandbox() {
  local csp nosniff
  csp=$(grep -i '^content-security-policy:' "$WORK/headers" | cut -d: -f2- | tr -d '\r' | sed -E 's/^ +| +$//g' | paste -sd '|' -)
  nosniff=$(grep -i '^x-content-type-options:' "$WORK/headers" | cut -d: -f2- | tr -d '\r' | sed -E 's/^ +| +$//g' | paste -sd '|' -)
  [ "$csp" = "sandbox" ] || fail "$1" "Expected one 'Content-Security-Policy: sandbox' header through the web app, got '$csp'."
  [ "$nosniff" = "nosniff" ] || fail "$1" "Expected 'X-Content-Type-Options: nosniff' through the web app, got '$nosniff'."
}

save() {
  echo "$2" > "$WORK/$1"
}

load() {
  cat "$WORK/$1"
}

sign_in() {
  # $1 email, $2 password. The body is written to a file so the password is not on a command line.
  jq -n --arg email "$1" --arg password "$2" '{email: $email, password: $password}' > "$WORK/login.json"
  http POST "$WEB/api/auth/login" -H 'Content-Type: application/json' --data-binary "@$WORK/login.json"
  rm -f "$WORK/login.json"
}

smoke() {
  local email password token auth
  email=$(env_value SEED_ADMIN_EMAIL)
  email=${email:-admin@localhost}
  password=$(env_value SEED_ADMIN_PASSWORD)
  [ -n "$password" ] || fail "setup" "SEED_ADMIN_PASSWORD is not in .env."

  # S1
  http GET "$WEB/login"
  expect_status "S1 GET /login" 200
  pass "S1 the sign-in page loads ($WEB/login)"

  # S2
  http GET "$API/health"
  expect_status "S2 API health" 200
  grep -q "Healthy" "$WORK/body" || fail "S2 API health" "Expected 'Healthy'. Body: $(body_excerpt)"
  pass "S2 $API/health is Healthy"

  # S3
  sign_in "$email" "$password"
  expect_status "S3 sign in with the .env admin through the web app" 200
  token=$(jq -r '.accessToken // empty' "$WORK/body")
  [ -n "$token" ] || fail "S3 sign in" "The response has no accessToken."
  echo "::add-mask::$token"
  save token "$token"
  : > "$WORK/body"
  pass "S3 POST $WEB/api/auth/login with the .env admin returns 200 and an access token"

  # S4
  sign_in "$email" 'Admin123!@#'
  expect_status "S4 the old default admin password is refused" 400
  pass "S4 signing in with the old default password Admin123!@# returns 400"

  auth=(-H "Authorization: Bearer $token")

  # S5: an organisation (EMS allows one per instance, so an existing one is used), an employee and a document type.
  local org_id
  http GET "$WEB/api/Organizations" "${auth[@]}"
  expect_status "S5 list organisations" 200
  org_id=$(jq -r '.[0].id // empty' "$WORK/body")
  if [ -z "$org_id" ]; then
    jq -n '{name: "CI Smoke Organisation", code: "CISMOKE", isActive: true}' > "$WORK/org.json"
    http POST "$WEB/api/Organizations" "${auth[@]}" -H 'Content-Type: application/json' --data-binary "@$WORK/org.json"
    expect_status "S5 create an organisation" 201
    org_id=$(jq -r '.id' "$WORK/body")
  fi
  save org_id "$org_id"

  jq -n --argjson org "$org_id" '{organizationId: $org, firstName: "Casey", lastName: "Smoke",
      email: "casey.smoke@example.com", dateOfBirth: "1990-01-01T00:00:00Z", dateJoined: "2024-01-02T00:00:00Z"}' \
    > "$WORK/employee.json"
  http POST "$WEB/api/Employees" "${auth[@]}" -H 'Content-Type: application/json' --data-binary "@$WORK/employee.json"
  expect_status "S5 create an employee" 201
  local employee_id
  employee_id=$(jq -r '.id' "$WORK/body")

  http GET "$WEB/api/Documents/types" "${auth[@]}"
  expect_status "S5 list document types" 200
  local type_id
  type_id=$(jq -r '[.[] | select(.isActive)][0].id // empty' "$WORK/body")
  [ -n "$type_id" ] || fail "S5 document types" "No active document type was seeded. Body: $(body_excerpt)"
  pass "S5 organisation $org_id, employee $employee_id and document type $type_id are ready"

  # S6: a PDF of exactly 15 x 1,048,576 bytes, uploaded through the web app's /api rewrite.
  local size=$((15 * 1048576))
  local pdf="$WORK/ci-15mb.pdf"
  {
    printf '%%PDF-1.4\n'
    head -c $((size - 9 - 7)) /dev/urandom
    printf '\n%%%%EOF\n'
  } > "$pdf"
  [ "$(stat -c %s "$pdf")" = "$size" ] || fail "S6 build the PDF" "The test PDF is $(stat -c %s "$pdf") bytes, not $size."

  http POST "$WEB/api/Documents" "${auth[@]}" \
    --form-string "employeeId=$employee_id" \
    --form-string "documentTypeId=$type_id" \
    --form-string "name=CI 15 MB document" \
    -F "file=@$pdf;type=application/pdf;filename=ci-15mb.pdf"
  expect_status "S6 upload a 15 MB PDF through $WEB/api/Documents" 201
  local document_id
  document_id=$(jq -r '.id' "$WORK/body")
  save document_id "$document_id"
  local expected_hash
  expected_hash=$(sha256sum "$pdf" | cut -d' ' -f1)
  save document_hash "$expected_hash"
  pass "S6 a $size-byte PDF uploads through the web app (document $document_id)"

  # S7
  download_and_compare "S7"

  # S8: one byte over the limit gets the API's own 413 file_too_large.
  local big="$WORK/ci-15mb-plus-1.pdf"
  { cat "$pdf"; printf 'x'; } > "$big"
  http POST "$WEB/api/Documents" "${auth[@]}" \
    --form-string "employeeId=$employee_id" \
    --form-string "documentTypeId=$type_id" \
    --form-string "name=CI too large" \
    -F "file=@$big;type=application/pdf;filename=ci-too-large.pdf"
  expect_status "S8 15 MB + 1 byte through the web app" 413
  [ "$(jq -r '.code // empty' "$WORK/body" 2> /dev/null)" = "file_too_large" ] \
    || fail "S8 15 MB + 1 byte" "Expected the API's file_too_large body. Body: $(body_excerpt)"
  pass "S8 a file of 15 MB + 1 byte gets the API's 413 file_too_large"
  rm -f "$big"

  # S9: a logo is public under /attachments/Organization.
  base64 -d > "$WORK/logo.png" <<< 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=='
  http POST "$WEB/api/Organizations/$org_id/logo" "${auth[@]}" -F "file=@$WORK/logo.png;type=image/png;filename=logo.png"
  expect_status "S9 upload an organisation logo" 200
  local logo_path
  logo_path=$(jq -r '.logoRelativePath // empty' "$WORK/body")
  [ -n "$logo_path" ] || fail "S9 upload a logo" "The response has no logoRelativePath. Body: $(body_excerpt)"
  case "$logo_path" in /*) ;; *) logo_path="/$logo_path" ;; esac
  save logo_path "$logo_path"
  check_logo "S9"
}

download_and_compare() {
  local token document_id expected_hash actual_hash
  token=$(load token)
  document_id=$(load document_id)
  expected_hash=$(load document_hash)
  get_with_retry "$1 download the document through the web app" "$WEB/api/Documents/$document_id/file" 200 \
    -H "Authorization: Bearer $token"
  actual_hash=$(sha256sum "$WORK/body" | cut -d' ' -f1)
  [ "$actual_hash" = "$expected_hash" ] \
    || fail "$1 download the document" "SHA-256 differs: uploaded $expected_hash, downloaded $actual_hash ($(stat -c %s "$WORK/body") bytes)."
  pass "$1 the downloaded document has the same SHA-256 ($expected_hash)"
  expect_sandbox "$1 download headers"
  pass "$1 the download has Content-Security-Policy: sandbox and nosniff through the web app"
}

check_logo() {
  local logo_path content_type
  logo_path=$(load logo_path)
  get_with_retry "$1 get the logo" "$WEB$logo_path" 200
  expect_sandbox "$1 logo headers"
  content_type=$(curl -sS -o /dev/null -w '%{content_type}' "$WEB$logo_path")
  [ "$content_type" = "image/png" ] || fail "$1 get the logo" "Expected image/png, got '$content_type'."
  pass "$1 the logo is served at $WEB$logo_path as image/png with Content-Security-Policy: sandbox and nosniff"
}

after_recreate() {
  download_and_compare "S10"
  check_logo "S11"
}

# run_refusal NAME EXPECTED_TEXT SECRET_VALUE docker-compose-run-arguments...
run_refusal() {
  local name="$1" expected="$2" secret="$3"
  shift 3
  local log="$WORK/refusal.log"
  timeout 180 docker compose run --rm -T "$@" > "$log" 2>&1
  local status=$?
  if [ $status -eq 124 ]; then
    fail "$name" "The API did not stop within 180 seconds. Last lines: $(tail -n 20 "$log")"
  fi
  # B14 round 2: a settings refusal is a clean exit with code 1, not a crash.
  if [ $status -ne 1 ]; then
    fail "$name" "Expected exit code 1, got $status. Last lines: $(tail -n 20 "$log")"
  fi
  if grep -q "Unhandled exception" "$log"; then
    fail "$name" "The refusal printed an 'Unhandled exception' dump. Last lines: $(tail -n 20 "$log")"
  fi
  grep -q "refused to start" "$log" || fail "$name" "No 'refused to start' line. Last lines: $(tail -n 20 "$log")"
  grep -q "$expected" "$log" || fail "$name" "The refusal does not name $expected. Last lines: $(tail -n 20 "$log")"
  if grep -qF -- "$secret" "$log"; then
    fail "$name" "The output contains the refused value."
  fi
  pass "$name: exit code $status, $(grep -m 1 -o 'refused to start: .*' "$log" | cut -c 1-160)"
}

refusals() {
  run_refusal "S12 example signing key" "Jwt:SigningKey" "change-me-use-a-long-random-32plus-char-secret" \
    --no-deps -e Jwt__SigningKey=change-me-use-a-long-random-32plus-char-secret ems-api
  run_refusal "S12 20-character signing key" "Jwt:SigningKey is too short" "Short-Key-20-chars-x" \
    --no-deps -e Jwt__SigningKey=Short-Key-20-chars-x ems-api
  run_refusal "S12 known admin password" "SeedAdmin:Password" 'Admin123!@#' \
    -e 'SeedAdmin__Password=Admin123!@#' ems-api
  run_refusal "S12 no EMS connection string" "ConnectionStrings:DefaultConnection is required" "Server=sqlserver" \
    --no-deps -e ConnectionStrings__DefaultConnection= ems-api
}

tools() {
  local user password status=""
  user=$(env_value MONGO_EXPRESS_USERNAME)
  user=${user:-admin}
  password=$(env_value MONGO_EXPRESS_PASSWORD)
  for attempt in $(seq 1 30); do
    status=$(curl -s -o /dev/null -w '%{http_code}' http://127.0.0.1:8081/ || true)
    [ "$status" != "000" ] && break
    sleep 2
  done
  [ "$status" = "401" ] || fail "S12 Mongo Express without a password" "Expected HTTP 401, got $status."
  pass "S12 Mongo Express without credentials returns 401"

  printf 'user = "%s:%s"\n' "$user" "$password" > "$WORK/me.curlrc"
  status=$(curl -s -o /dev/null -w '%{http_code}' -K "$WORK/me.curlrc" http://127.0.0.1:8081/ || true)
  rm -f "$WORK/me.curlrc"
  [ "$status" = "200" ] || fail "S12 Mongo Express with the .env password" "Expected HTTP 200, got $status."
  pass "S12 Mongo Express with the .env credentials returns 200"
}

case "$MODE" in
  smoke) smoke && summary ;;
  after-recreate) after_recreate && summary ;;
  refusals) refusals && summary ;;
  tools) tools && summary ;;
  *)
    echo "::error title=Docker smoke::Unknown mode '$MODE' (smoke, after-recreate, refusals or tools)."
    exit 1
    ;;
esac
