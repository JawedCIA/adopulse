#!/usr/bin/env bash
# Container images for the package workflow (F-075). Runs on the host (the CI runner), where docker is; the images'
# contents are staged first in the dev container by deploy/container/build.sh.
#
#   deploy/container/images.sh build <version> <repository>
#       Builds AdoPulse and the demo mock for amd64 and arm64 as <repository>/adopulse:<version>-<arch> and
#       <repository>/adopulse-demo-mock:<version>-<arch>. The Dockerfiles only copy files onto a multi-arch base image,
#       so both architectures build on one machine without emulation. They are built without attestations (provenance,
#       SBOM), as plain images: an attestation's blobs do not survive docker save and load, and the push then fails with
#       "unknown blob". Saves every image to
#       artifacts/images/<image>-<arch>.tar (for the arm64 check and the release job), and the AdoPulse image of each
#       architecture, tagged <repository>/adopulse:<version>, to artifacts/release/AdoPulse-<version>-docker-<arch>.tar.gz
#       with its .sha256, for networks without internet (docker load).
#   deploy/container/images.sh load <arch|all>
#       Loads the saved images of that architecture (or all) from artifacts/images.
#   deploy/container/images.sh smoke <version> <repository> <arch> [--skip-scan]
#       Runs tests/container/smoke.sh on that architecture's images. --skip-scan leaves out the secret scan of the
#       image's files, which needs the dev container (the files are the same on every architecture).
#   deploy/container/images.sh push <version> <repository>
#       Pushes the per-architecture images, then combines them into <version> and, for a version without a suffix,
#       latest. Only a tag's version is pushed, never a branch build (0.0.0-<commit>). Sign in first (docker login).
#
# The repository is lowercased (registries require it): ghcr.io/JawedCIA becomes ghcr.io/jawedcia. IMAGE_SOURCE, when
# set, is recorded as the images' org.opencontainers.image.source label (the registry links the image to the repository
# by it). ADOPULSE_ARTIFACTS overrides the artifacts folder.
set -euo pipefail

cd "$(dirname "$0")/../.."
artifacts="${ADOPULSE_ARTIFACTS:-$(pwd)/artifacts}"
version_pattern='^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z]+(\.[0-9A-Za-z]+)*)?$'
branch_pattern='^0\.0\.0-[0-9a-f]{7}$'
repository_pattern='^[a-z0-9]([a-z0-9.-]*[a-z0-9])?(:[0-9]+)?(/[a-z0-9]([a-z0-9._-]*[a-z0-9])?)+$'
architectures=(amd64 arm64)
# image name, Dockerfile, staged folder
images=("adopulse deploy/container/Dockerfile container/adopulse"
        "adopulse-demo-mock deploy/container/mock.Dockerfile container/mock")

die() { echo "images: $*" >&2; exit 1; }

check_version() {
  [[ "$1" =~ $version_pattern || "$1" =~ $branch_pattern ]] || die "'$1' is not a version"
}

check_repository() {
  local repository="${1,,}"
  [[ "$repository" =~ $repository_pattern ]] || die "'$1' is not an image repository, such as ghcr.io/owner"
  echo "$repository"
}

check_architecture() {
  local arch
  for arch in "${architectures[@]}"; do [[ "$1" == "$arch" ]] && return 0; done
  die "unknown architecture '$1': use amd64 or arm64"
}

build() {
  local version="$1" repository="$2"
  local out="$artifacts/images" release="$artifacts/release"
  rm -rf "$out"
  mkdir -p "$out" "$release"
  local labels=(--label "org.opencontainers.image.version=$version")
  [[ -n "${IMAGE_SOURCE:-}" ]] && labels+=(--label "org.opencontainers.image.source=$IMAGE_SOURCE")
  local arch entry name dockerfile folder
  for arch in "${architectures[@]}"; do
    for entry in "${images[@]}"; do
      read -r name dockerfile folder <<<"$entry"
      folder="$artifacts/$folder"
      [[ -d "$folder/app" ]] || die "$folder/app is missing: stage it first with deploy/container/build.sh (in the dev container)"
      docker build -q --platform "linux/$arch" --provenance=false --sbom=false "${labels[@]}" -f "$dockerfile" -t "$repository/$name:$version-$arch" "$folder" >/dev/null
      docker save -o "$out/$name-$arch.tar" "$repository/$name:$version-$arch"
      echo "$repository/$name:$version-$arch"
    done
    # The archive for networks without internet holds the image under the name compose uses.
    local archive="AdoPulse-$version-docker-$arch.tar.gz"
    docker tag "$repository/adopulse:$version-$arch" "$repository/adopulse:$version"
    docker save "$repository/adopulse:$version" | gzip -9 > "$release/$archive"
    docker rmi "$repository/adopulse:$version" >/dev/null
    (cd "$release" && sha256sum "$archive" > "$archive.sha256")
    echo "$release/$archive"
  done
}

load() {
  local which="$1" arch file
  [[ "$which" == "all" ]] || check_architecture "$which"
  for arch in "${architectures[@]}"; do
    [[ "$which" == "all" || "$which" == "$arch" ]] || continue
    for file in "$artifacts/images/"*"-$arch.tar"; do
      [[ -f "$file" ]] || die "no saved $arch images in $artifacts/images: run build first"
      docker load -q -i "$file"
    done
  done
}

smoke() {
  local version="$1" repository="$2" arch="$3" skip_scan="$4"
  check_architecture "$arch"
  SMOKE_APP_IMAGE="$repository/adopulse:$version-$arch" SMOKE_MOCK_IMAGE="$repository/adopulse-demo-mock:$version-$arch" \
    SMOKE_SKIP_SCAN="$skip_scan" tests/container/smoke.sh
}

push() {
  local version="$1" repository="$2"
  [[ "$version" =~ $version_pattern && ! "$version" =~ $branch_pattern ]] || die "only a tag's version is pushed, not '$version'"
  local entry name dockerfile folder arch
  for entry in "${images[@]}"; do
    read -r name dockerfile folder <<<"$entry"
    local sources=()
    for arch in "${architectures[@]}"; do
      docker push -q "$repository/$name:$version-$arch" >/dev/null
      sources+=("$repository/$name:$version-$arch")
    done
    local tags=(-t "$repository/$name:$version")
    [[ "$version" == *-* ]] || tags+=(-t "$repository/$name:latest")
    docker buildx imagetools create "${tags[@]}" "${sources[@]}"
    echo "$repository/$name:$version"
  done
}

case "${1:-}" in
  build) [[ $# -eq 3 ]] || die "usage: build <version> <repository>"
         check_version "$2"; repository="$(check_repository "$3")"; build "$2" "$repository" ;;
  load)  [[ $# -eq 2 ]] || die "usage: load <amd64|arm64|all>"; load "$2" ;;
  smoke) [[ $# -eq 4 || ( $# -eq 5 && "$5" == "--skip-scan" ) ]] || die "usage: smoke <version> <repository> <arch> [--skip-scan]"
         check_version "$2"; repository="$(check_repository "$3")"; smoke "$2" "$repository" "$4" "$([[ $# -eq 5 ]] && echo 1 || echo 0)" ;;
  push)  [[ $# -eq 3 ]] || die "usage: push <version> <repository>"
         check_version "$2"; repository="$(check_repository "$3")"; push "$2" "$repository" ;;
  *) die "usage: build <version> <repository> | load <arch|all> | smoke <version> <repository> <arch> [--skip-scan] | push <version> <repository>" ;;
esac
