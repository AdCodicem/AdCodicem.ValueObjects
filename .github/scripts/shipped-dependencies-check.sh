#!/usr/bin/env bash
# Keeps .github/shipped-dependencies true to what the packages ship, and renovate.json's "Shipped" rule equal to
# it, so that Renovate titles fix(deps) every update that changes a package, and no other. The list names the
# shipped dependencies, and marks `!` the packages a project under src/ references without shipping anything of them.
#   - every <dependency> of every packed nuspec, the packages' own aside, must be listed as shipped;
#   - every package a project under src/ references must be listed, as shipped or as `!`: a reference added
#     there, a polyfill compiled into the generator for instance, is classified on the pull request that adds it;
#   - every shipped line must be such a dependency or such a reference, and every `!` line such a reference,
#     so that the list names nothing that is gone;
#   - renovate.json's packageRule whose description starts with "Shipped" names exactly the shipped lines.
# IDs are compared without regard to case, as NuGet compares them.
#
# Usage: shipped-dependencies-check.sh [packages-dir]   (default artifacts/packages)
# ci.yml runs it after the pack. SHIPPED_DEPENDENCIES and RENOVATE_CONFIG override the paths of the list and of the
# Renovate configuration (tests).
set -euo pipefail

packages_dir="${1:-artifacts/packages}"
list="${SHIPPED_DEPENDENCIES:-.github/shipped-dependencies}"
root="$(cd "$(dirname "$0")/../.." && pwd)"
renovate="${RENOVATE_CONFIG:-$root/renovate.json}"

shopt -s nullglob
packages=("$packages_dir"/*.nupkg)
if (( ${#packages[@]} == 0 )); then
  echo "::error::No package in $packages_dir; run dotnet pack first." >&2
  exit 1
fi

lower() { tr '[:upper:]' '[:lower:]'; }
lines="$(sed -e 's/#.*//' -e 's/[[:space:]]//g' "$list" | sed '/^$/d' | lower)"
shipped="$(sed '/^!/d' <<<"$lines" | LC_ALL=C sort -u)"
not_shipped="$(sed -n 's/^!//p' <<<"$lines" | LC_ALL=C sort -u)"
declared="$(for package in "${packages[@]}"; do unzip -p "$package" '*.nuspec'; done |
  { grep -oP '<dependency\b[^>]*\bid="\K[^"]+' || true; } | lower | sed '/^adcodicem\.valueobjects\(\.\|$\)/d' |
  LC_ALL=C sort -u)"
referenced="$(cat "$root"/src/*/*.csproj "$root"/src/Directory.Build.* |
  { grep -oP '<PackageReference\b[^>]*\bInclude="\K[^"]+' || true; } | lower | LC_ALL=C sort -u)"
renovate_rules="$(jq -er '[.packageRules[] | select((.description // "") | startswith("Shipped"))] | length' "$renovate")"
if [[ "$renovate_rules" -ne 1 ]]; then
  echo "::error file=$renovate::Expected one packageRule whose description starts with \"Shipped\", found $renovate_rules." >&2
  exit 1
fi
titled_fix="$(jq -r '.packageRules[] | select((.description // "") | startswith("Shipped")) | .matchPackageNames[]' \
  "$renovate" | lower | LC_ALL=C sort -u)"

status=0
# Prints the lines of $1 that $2 lacks, one per line.
missing_from() { LC_ALL=C comm -23 <(sed '/^$/d' <<<"$1") <(sed '/^$/d' <<<"$2"); }
report() { # <message> <ids>
  local id
  while read -r id; do
    [[ -n "$id" ]] || continue
    echo "::error file=$list::$id ${1}" >&2
    status=1
  done <<<"$2"
}

# A Renovate vulnerability update can pin a transitive dependency of a package that the list does not name yet. Its
# pull request opens as build(deps): add the line here and to renovate.json's rule on its branch, and retitle it
# fix(deps): before it merges, since Renovate titled it from the base branch's configuration.
hint=""
if [[ "${GITHUB_HEAD_REF:-}" == renovate/* ]]; then
  hint=" On this Renovate pull request, retitle it fix(deps): after adding the line, or it merges as build(deps)."
fi
report "is a dependency of a package but is not listed as shipped: a Renovate update of it would land as build(deps) and release nothing.$hint" \
  "$(missing_from "$declared" "$shipped")"
report "is referenced by a project under src/ but not listed: list it as shipped, or as \`!\` if no package ships anything of it." \
  "$(missing_from "$referenced" "$(printf '%s\n' "$shipped" "$not_shipped" | LC_ALL=C sort -u)")"
report "is listed as shipped, but no package declares it and no project under src/ references it." \
  "$(missing_from "$shipped" "$(printf '%s\n' "$declared" "$referenced" | LC_ALL=C sort -u)")"
report "is listed as \`!\`, but no project under src/ references it." \
  "$(missing_from "$not_shipped" "$referenced")"
report "is listed both as shipped and as \`!\`." \
  "$(LC_ALL=C comm -12 <(echo "$shipped") <(echo "$not_shipped") | sed '/^$/d')"
report "is listed as shipped but missing from renovate.json's \"Shipped\" rule: Renovate would title its updates build(deps)." \
  "$(missing_from "$shipped" "$titled_fix")"
report "is in renovate.json's \"Shipped\" rule but not listed as shipped here." \
  "$(missing_from "$titled_fix" "$shipped")"

if (( status == 0 )); then
  echo "$(grep -c . <<<"$shipped") shipped dependencies listed, the $(grep -c . <<<"$declared") the nuspecs declare among them; $(grep -c . <<<"$not_shipped") referenced packages ship nothing."
fi
exit "$status"
