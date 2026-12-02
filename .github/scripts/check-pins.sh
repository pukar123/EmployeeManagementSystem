#!/usr/bin/env bash
# B15: every container image is pinned to a digest and every GitHub Action to a full commit SHA.
# Run by the "Docker build and smoke test" CI job from the repository root. Prints one notice listing every pinned
# reference, and one ::error annotation per reference that is not pinned. Exit code 1 when anything is not pinned.
#
# Images: each `FROM` line in the three Dockerfiles and each `image:` key in docker-compose.yml and the CI workflow
# must read `name:tag@sha256:<64 hex>` (the readable tag stays in the reference). `FROM <stage>` lines that name an
# earlier build stage (for example `FROM base AS deps`) are internal and skipped.
# Actions: each `uses:` in the CI workflow must end in `@<40 hex>`.

set -uo pipefail

DOCKERFILES=(EMS.API/Dockerfile Pukar.Usermanagement/Pukar.Usermanagement.Host/Dockerfile ems-web/Dockerfile)
IMAGE_FILES=(docker-compose.yml .github/workflows/ci.yml)
WORKFLOW=.github/workflows/ci.yml

PINNED_IMAGE='^[^@[:space:]]+:[^@[:space:]]+@sha256:[0-9a-f]{64}$'
PINNED_ACTION='^[^@[:space:]]+@[0-9a-f]{40}$'

failed=0
checked=0
pinned=()

problem() {
  echo "::error file=$1,line=$2,title=Not pinned::$3"
  failed=1
}

for file in "${DOCKERFILES[@]}"; do
  if [ ! -f "$file" ]; then
    problem "$file" 1 "$file is missing; update .github/scripts/check-pins.sh if it moved."
    continue
  fi
  stages=()
  while IFS=: read -r line text; do
    # FROM [--platform=...] <image> [AS <name>]
    read -r -a words <<< "$text"
    image=""
    alias=""
    for ((i = 1; i < ${#words[@]}; i++)); do
      word="${words[$i]}"
      case "$word" in
        --*) continue ;;
      esac
      if [ -z "$image" ]; then
        image="$word"
      elif [ "${word,,}" = "as" ] && [ $((i + 1)) -lt ${#words[@]} ]; then
        alias="${words[$((i + 1))]}"
        break
      fi
    done
    internal=0
    for stage in "${stages[@]}"; do
      [ "${image,,}" = "${stage,,}" ] && internal=1
    done
    [ -n "$alias" ] && stages+=("$alias")
    [ $internal -eq 1 ] && continue
    checked=$((checked + 1))
    if [[ "$image" =~ $PINNED_IMAGE ]]; then
      pinned+=("$file:$line $image")
    else
      problem "$file" "$line" "FROM $image must be written name:tag@sha256:<digest>."
    fi
  done < <(grep -n -i -E '^[[:space:]]*FROM[[:space:]]' "$file")
done

for file in "${IMAGE_FILES[@]}"; do
  while IFS=: read -r line text; do
    image=$(sed -E 's/^[[:space:]]*image:[[:space:]]*//; s/[[:space:]]+#.*$//; s/^["'\'']//; s/["'\'']$//' <<< "$text")
    checked=$((checked + 1))
    if [[ "$image" =~ $PINNED_IMAGE ]]; then
      pinned+=("$file:$line $image")
    else
      problem "$file" "$line" "image: $image must be written name:tag@sha256:<digest>."
    fi
  done < <(grep -n -E '^[[:space:]]*image:[[:space:]]' "$file")
done

actions=0
while IFS=: read -r line text; do
  action=$(sed -E 's/^[[:space:]]*(-[[:space:]]+)?uses:[[:space:]]*//; s/[[:space:]]+#.*$//' <<< "$text")
  case "$action" in
    ./*) continue ;;
  esac
  if [[ "$action" =~ $PINNED_ACTION ]]; then
    actions=$((actions + 1))
  else
    problem "$WORKFLOW" "$line" "uses: $action must be pinned to a full 40-character commit SHA (version in a comment)."
  fi
done < <(grep -n -E '^[[:space:]]*(-[[:space:]]+)?uses:[[:space:]]' "$WORKFLOW")

if [ $checked -eq 0 ]; then
  echo "::error title=Not pinned::No image references were found; the check found nothing to check."
  failed=1
fi

if [ $failed -eq 0 ]; then
  message=$(printf '%s\n' "${pinned[@]}")
  message=${message//'%'/'%25'}
  message=${message//$'\n'/'%0A'}
  echo "::notice title=Pinned: ${#pinned[@]} images by digest and $actions actions by SHA::$message"
fi

exit $failed
