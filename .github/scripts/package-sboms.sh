#!/usr/bin/env bash
# Writes a CycloneDX SBOM of every packable project under src/, <PackageId>.<version>.cdx.json, from the restore graph
# the pack left in artifacts/obj/: the NuGet packages each package depends on at run time, transitively, with the
# AdCodicem.ValueObjects packages it references among them. Development-only references (MinVer, PolySharp, the Roslyn
# analyzers' own checks, anything PrivateAssets="all") are left out, as they are of the nuspec. The main package's SBOM
# also lists the generator and the code fix it bundles, and the Roslyn closure they are compiled against, which the
# consumer's compiler provides.
#
# Usage: package-sboms.sh <version> [out-dir]   (default artifacts/sbom)
#   Run after the pack, which restored src/: the tool reads project.assets.json and restores nothing itself.
#
# The CycloneDX tool (.config/dotnet-tools.json) reads a project reference's version from the project file, where
# MinVer has not run, so it names every AdCodicem.ValueObjects package at 1.0.0; the packages share one version
# (ADR 0010), which this script writes in its place, and it fails when any other version of one is left.
#
# release.yml attaches the files to the GitHub Release and attests them with the packages; ci.yml runs the script on
# every pull request, so that a change that breaks it fails there rather than at release time.
set -euo pipefail

version="${1:?version required}"
out="${2:-artifacts/sbom}"
cd "$(dirname "$0")/../.."

dotnet tool restore >/dev/null
mkdir -p "$out"
rm -f "$out"/*.cdx.json

sbom() { # <project>
  local project="$1" properties id file
  properties="$(dotnet msbuild "$project" -nologo -getProperty:IsPackable -getProperty:PackageId)"
  [[ "$(jq -r .Properties.IsPackable <<<"$properties")" == true ]] || return 0
  id="$(jq -r .Properties.PackageId <<<"$properties")"
  file="$id.$version.cdx.json"
  # --recursive with --include-project-references, so that the AdCodicem.ValueObjects packages a package references
  # are components; the tool's hint to drop --recursive does not apply then. Its output is shown only on failure.
  local log
  if ! log="$(dotnet dotnet-CycloneDX "$project" --recursive --include-project-references --set-nuget-purl \
      --exclude-dev --base-intermediate-output-path artifacts/obj --disable-package-restore \
      --set-name "$id" --set-version "$version" --set-type Library \
      --output-format Json --output "$out" --filename "$file" 2>&1)"; then
    echo "$log" >&2
    echo "::error::The CycloneDX tool failed on $project." >&2
    return 1
  fi
  # The generator and the code fix are assemblies AdCodicem.ValueObjects bundles under analyzers/, never NuGet packages
  # of their own: no package URL for them, which a scanner would look up on nuget.org in vain.
  jq --arg v "$version" '
    walk(if type == "string" then sub("^(?<p>pkg:nuget/AdCodicem\\.ValueObjects[^@]*)@1\\.0\\.0$"; "\(.p)@\($v)") else . end)
    | (.components[]? | select(.name | test("^AdCodicem\\.ValueObjects(\\.|$)")) | .version) |= $v
    | (.components[]? | select(.name == "AdCodicem.ValueObjects.Generators" or .name == "AdCodicem.ValueObjects.CodeFixes"))
      |= del(.purl)' \
    "$out/$file" > "$out/$file.tmp"
  mv "$out/$file.tmp" "$out/$file"
  if jq -e --arg v "$version" '[.. | strings | select(test("^pkg:nuget/AdCodicem\\.ValueObjects[^@]*@")
      and (endswith("@" + $v) | not))] | length > 0' "$out/$file" >/dev/null; then
    echo "::error::$file names an AdCodicem.ValueObjects package at another version than $version." >&2
    return 1
  fi
  echo "$file: $(jq '.components | length' "$out/$file") components"
}
export -f sbom
export version out

# Four at a time: each one is an MSBuild evaluation and a run of the tool, a few seconds apiece.
printf '%s\0' src/*/*.csproj | xargs -0 -n 1 -P 4 bash -c 'sbom "$1"' _
