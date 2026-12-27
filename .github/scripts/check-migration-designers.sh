#!/usr/bin/env bash
# B23: every EF Core migration has its Designer file, and every Designer carries the right [Migration] id and
# [DbContext]. Run by the "Database migrations check" CI job (step "Migration Designer files (B23)") and locally from
# the repository root with:
#
#   bash .github/scripts/check-migration-designers.sh
#
# Why: a migration class is partial, so a missing Designer still builds, and EF (and the history checks in CI, which
# count [Migration] attributes) then simply leave that migration out. Only a file check catches it (B02 found one).
#
# Rules, for each registered migrations folder below (only *.cs files directly in the folder):
#   R1  every *.cs file is a migration (<14 digits>_<Name>.cs), a Designer (<14 digits>_<Name>.Designer.cs) or listed
#       in that folder's EXCLUDED list (today only the model snapshot); anything else fails.
#   R2  every migration <id>.cs has <id>.Designer.cs.
#   R3  every Designer <id>.Designer.cs has <id>.cs.
#   R4  every Designer has exactly one [Migration("<id>")] line, and the id equals its file name.
#   R5  every Designer has exactly one [DbContext(typeof(<context>))] line naming the folder's context (a namespace-
#       qualified name is accepted).
#   R6  no migration <id>.cs holds a [Migration( or [DbContext( attribute line (EF puts them in the Designer only).
#   R7  no [Migration] id appears in two Designers, within a folder or across folders.
#   R8  each folder's snapshot exists, names the folder's context in [DbContext] and has no [Migration] line.
#   R9  no *ModelSnapshot.cs exists in a folder that is not registered here (outside bin, obj, node_modules, .git).
# Attribute lines count only when their first non-blank character is "[", so commented-out attributes are ignored.
# A UTF-8 BOM and CR (Windows line endings) are removed before reading.
#
# Output: one ::error annotation per problem (all problems are reported), one ::notice when everything passes.
# Exit code 0 when everything passes, 1 otherwise. Needs bash 3.2+ (no associative arrays), grep -E, sed, tr, find,
# sort, so it runs on the Ubuntu runner, Linux, macOS's stock bash and Git Bash on Windows.

set -uo pipefail
export LC_ALL=C

# Run from the repository root, wherever the script is called from.
cd "$(dirname "$0")/../.." || exit 1

# Registered migrations folders: path, short label for the notice, DbContext class, excluded files (space-separated).
FOLDERS=("EMS.Domain/Database/Migrations" "Pukar.Usermanagement/Pukar.Usermanagement.Domain/Migrations")
LABELS=("EMS.Domain" "UM")
CONTEXTS=("AppDbContext" "UserManagementDbContext")
SNAPSHOTS=("AppDbContextModelSnapshot.cs" "UserManagementDbContextModelSnapshot.cs")
EXCLUDED=("AppDbContextModelSnapshot.cs" "UserManagementDbContextModelSnapshot.cs")

MIGRATION_NAME='^[0-9]{14}_[A-Za-z][A-Za-z0-9_]*\.cs$'
DESIGNER_NAME='^[0-9]{14}_[A-Za-z][A-Za-z0-9_]*\.Designer\.cs$'
MIGRATION_ATTR='^[[:space:]]*\[Migration\("[^"]+"\)\]'
DBCONTEXT_ATTR='^[[:space:]]*\[DbContext\(typeof\([A-Za-z0-9_.]+\)\)\]'
ANY_ATTR='^[[:space:]]*\[(Migration|DbContext)\('
BOM=$(printf '\357\273\277')
TITLE="Migration Designer check"

failed=0
work=$(mktemp -d "${TMPDIR:-/tmp}/b23.XXXXXX") || exit 1
trap 'rm -rf "$work"' EXIT
ids_file="$work/ids"   # <id>|<designer path>, one line per Designer and id
: > "$ids_file"

problem() { # file, line (may be empty), message
  if [ -n "$2" ]; then
    echo "::error file=$1,line=$2,title=$TITLE::$3"
  else
    echo "::error file=$1,title=$TITLE::$3"
  fi
  failed=1
}

# The file's text without a BOM or CRs, so line numbers stay the same.
normalised() {
  tr -d '\r' < "$1" | sed "1s/^$BOM//"
}

summary=""
for ((f = 0; f < ${#FOLDERS[@]}; f++)); do
  dir="${FOLDERS[$f]}"
  context="${CONTEXTS[$f]}"
  if [ ! -d "$dir" ]; then
    problem "$dir" "" "R1: registered migrations folder $dir is missing; update .github/scripts/check-migration-designers.sh if it moved."
    continue
  fi

  migrations=0
  while IFS= read -r path; do
    name="${path##*/}"
    case " ${EXCLUDED[$f]} " in
      *" $name "*) continue ;;
    esac

    if [[ "$name" =~ $DESIGNER_NAME ]]; then
      id="${name%.Designer.cs}"
      text=$(normalised "$path")

      # R3
      [ -f "$dir/$id.cs" ] || problem "$path" "" "R3: orphan Designer; $id.cs is missing (expected next to $name)."

      # R4
      lines=$(grep -n -E "$MIGRATION_ATTR" <<< "$text")
      count=0
      [ -n "$lines" ] && count=$(grep -c '' <<< "$lines")
      if [ "$count" -eq 0 ]; then
        problem "$path" "" "R4: no [Migration] attribute; expected [Migration(\"$id\")]."
      else
        if [ "$count" -gt 1 ]; then
          first=${lines%%:*}
          problem "$path" "$first" "R4: more than one [Migration] attribute ($count); expected exactly one, [Migration(\"$id\")]."
        fi
        while IFS=: read -r line attr; do
          found=$(sed -E 's/^[[:space:]]*\[Migration\("([^"]+)"\)\].*$/\1/' <<< "$attr")
          echo "$found|$path" >> "$ids_file"
          [ "$found" = "$id" ] || problem "$path" "$line" "R4: [Migration] id $found does not match file name $id."
        done <<< "$lines"
      fi

      # R5
      lines=$(grep -n -E "$DBCONTEXT_ATTR" <<< "$text")
      count=0
      [ -n "$lines" ] && count=$(grep -c '' <<< "$lines")
      if [ "$count" -eq 0 ]; then
        problem "$path" "" "R5: no [DbContext] attribute; expected [DbContext(typeof($context))]."
      else
        if [ "$count" -gt 1 ]; then
          first=${lines%%:*}
          problem "$path" "$first" "R5: more than one [DbContext] attribute ($count); expected exactly one, [DbContext(typeof($context))]."
        fi
        while IFS=: read -r line attr; do
          type=$(sed -E 's/^[[:space:]]*\[DbContext\(typeof\(([A-Za-z0-9_.]+)\)\)\].*$/\1/' <<< "$attr")
          [ "${type##*.}" = "$context" ] || problem "$path" "$line" "R5: [DbContext] names $type; this folder's context is $context."
        done <<< "$lines"
      fi

    elif [[ "$name" =~ $MIGRATION_NAME ]]; then
      id="${name%.cs}"
      migrations=$((migrations + 1))

      # R2
      [ -f "$dir/$id.Designer.cs" ] || problem "$path" "" "R2: migration $id has no Designer; expected $id.Designer.cs next to it."

      # R6
      while IFS=: read -r line attr; do
        [ -n "$line" ] || continue
        problem "$path" "$line" "R6: migration file holds an attribute line; [Migration] and [DbContext] belong in $id.Designer.cs only."
      done <<< "$(normalised "$path" | grep -n -E "$ANY_ATTR")"

    else
      problem "$path" "" "R1: $name is not a migration, Designer or listed helper (expected <14 digits>_<Name>.cs or <14 digits>_<Name>.Designer.cs, or add it to EXCLUDED in .github/scripts/check-migration-designers.sh)."
    fi
  done < <(find "$dir" -maxdepth 1 -type f -name '*.cs' | sed 's|^\./||' | sort)

  # R8
  snapshot="$dir/${SNAPSHOTS[$f]}"
  if [ ! -f "$snapshot" ]; then
    problem "$snapshot" "" "R8: model snapshot ${SNAPSHOTS[$f]} is missing from $dir."
  else
    text=$(normalised "$snapshot")
    seen=0
    while IFS=: read -r line attr; do
      [ -n "$line" ] || continue
      seen=1
      type=$(sed -E 's/^[[:space:]]*\[DbContext\(typeof\(([A-Za-z0-9_.]+)\)\)\].*$/\1/' <<< "$attr")
      [ "${type##*.}" = "$context" ] || problem "$snapshot" "$line" "R8: snapshot [DbContext] names $type; this folder's context is $context."
    done <<< "$(grep -n -E "$DBCONTEXT_ATTR" <<< "$text")"
    [ $seen -eq 1 ] || problem "$snapshot" "" "R8: snapshot has no [DbContext] attribute; expected [DbContext(typeof($context))]."
    while IFS=: read -r line attr; do
      [ -n "$line" ] || continue
      problem "$snapshot" "$line" "R8: snapshot holds a [Migration] attribute; only Designers have one."
    done <<< "$(grep -n -E "$MIGRATION_ATTR" <<< "$text")"
  fi

  summary="$summary${summary:+, }${LABELS[$f]}: $migrations migrations"
done

# R7: an id in more than one Designer (one Designer with the same id twice is R4, not R7).
sort -u "$ids_file" > "$work/ids-unique"
for id in $(cut -d'|' -f1 "$work/ids-unique" | uniq -d); do
  holders=$(awk -F'|' -v id="$id" '$1 == id { print $2 }' "$work/ids-unique")
  others=$(tr '\n' ' ' <<< "$holders" | sed 's/ $//')
  while IFS= read -r path; do
    problem "$path" "" "R7: [Migration] id $id is used by more than one Designer: $others."
  done <<< "$holders"
done

# R9: a model snapshot in a folder that is not registered above.
while IFS= read -r path; do
  folder="${path%/*}"
  registered=0
  for dir in "${FOLDERS[@]}"; do
    [ "$folder" = "$dir" ] && registered=1
  done
  [ $registered -eq 1 ] || problem "$path" "" "R9: migrations folder $folder not covered by B23 check; register it in .github/scripts/check-migration-designers.sh."
done < <(find . \( -name bin -o -name obj -o -name node_modules -o -name .git \) -prune -o -type f -name '*ModelSnapshot.cs' -print | sed 's|^\./||' | sort)

if [ $failed -eq 0 ]; then
  echo "::notice title=Migration Designer files::$summary; every migration has a matching Designer with the right [Migration] id and [DbContext]."
fi

exit $failed
