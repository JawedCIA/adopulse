#!/usr/bin/env bash
# Release files for the package workflow (F-082).
#
#   deploy/release-files.sh version <ref type> <ref name> <commit> <release>
#       Prints the package version: a tag must be [v]X.Y.Z[-suffix] (the v is dropped); a branch gives
#       0.0.0-<short commit>. A release (<release> = true) is allowed only from a tag. Fails before anything is built.
#   deploy/release-files.sh files <version>
#       For each target in deploy/package-targets, copies artifacts/AdoPulse-<target>.zip (built by the gate) to
#       artifacts/release/AdoPulse-<version>-<target>.zip and writes its .sha256 beside it (sha256sum format).
#
# ADOPULSE_ARTIFACTS overrides the artifacts folder (tests use it).
set -euo pipefail

cd "$(dirname "$0")/.."
artifacts="${ADOPULSE_ARTIFACTS:-$(pwd)/artifacts}"
targets="deploy/package-targets"
version_pattern='^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z]+(\.[0-9A-Za-z]+)*)?$'

die() { echo "release-files: $*" >&2; exit 1; }

version() {
  local ref_type="$1" ref_name="$2" commit="$3" release="$4"
  [[ "$commit" =~ ^[0-9a-f]{40}$ ]] || die "the commit must be a full SHA"
  case "$ref_type" in
    tag)
      local version="${ref_name#v}"
      [[ "$version" =~ $version_pattern ]] || die "the tag '$ref_name' is not a version: use [v]X.Y.Z or [v]X.Y.Z-suffix"
      echo "$version"
      ;;
    branch)
      [[ "$release" != "true" ]] || die "a draft release is made only from a tag: run the workflow on a tag, or without release"
      echo "0.0.0-${commit:0:7}"
      ;;
    *) die "unknown ref type '$ref_type'" ;;
  esac
}

files() {
  local version="$1"
  [[ "$version" =~ $version_pattern || "$version" =~ ^0\.0\.0-[0-9a-f]{7}$ ]] || die "'$version' is not a version"
  local out="$artifacts/release"
  rm -rf "$out"
  mkdir -p "$out"
  local target script staged
  while read -r -u 3 target script staged; do
    [[ -z "$target" || "$target" == \#* ]] && continue
    local package="$artifacts/AdoPulse-$target.zip"
    [[ -f "$package" ]] || die "$package is missing: the gate builds it (./verify.sh)"
    local name="AdoPulse-$version-$target.zip"
    cp "$package" "$out/$name"
    (cd "$out" && sha256sum "$name" > "$name.sha256")
    echo "$out/$name"
  done 3< "$targets"
}

case "${1:-}" in
  version) [[ $# -eq 5 ]] || die "usage: version <ref type> <ref name> <commit> <release>"; version "$2" "$3" "$4" "$5" ;;
  files)   [[ $# -eq 2 ]] || die "usage: files <version>"; files "$2" ;;
  *) die "usage: version <ref type> <ref name> <commit> <release> | files <version>" ;;
esac
