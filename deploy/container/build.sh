#!/usr/bin/env bash
# Stages the container images' contents (F-075), built by the pinned toolchain in the dev container:
#   artifacts/container/adopulse/  the API with the built web app (framework-dependent and portable, so one build serves
#                                  amd64 and arm64), and an empty data/ that becomes the image's /data
#   artifacts/container/mock/      the mock Azure DevOps server for the demo, and an empty demo/ for its volume
# Then build the images on the host (Docker is not inside the dev container):
#
#   docker compose -f compose.dev.yaml run --rm dev ./deploy/container/build.sh
#   docker build -f deploy/container/Dockerfile -t adopulse:local artifacts/container/adopulse
#   docker build -f deploy/container/mock.Dockerfile -t adopulse-demo-mock:local artifacts/container/mock
set -euo pipefail

# Only in the dev container (F-004), which pins the SDK and Node this build expects.
if [[ "${ADOPULSE_DEV_CONTAINER:-}" != "1" ]]; then
  echo "deploy/container/build.sh runs only inside the dev container. Use:" >&2
  echo "  docker compose -f compose.dev.yaml run --rm -T dev ./deploy/container/build.sh" >&2
  exit 2
fi

cd "$(dirname "$0")/../.."
root=$(pwd)
out="$root/artifacts/container"

rm -rf "$out"
mkdir -p "$out/adopulse/app/wwwroot" "$out/adopulse/data" "$out/mock/app" "$out/mock/demo"

echo "==> Building the web app"
npm --prefix web run --silent build

echo "==> Publishing the API (framework-dependent, portable)"
dotnet publish src/AdoPulse.Api -c Release -p:DebugType=none -p:DebugSymbols=false -p:OpenApiGenerateDocuments=false \
  -o "$out/adopulse/app" --nologo -v q
rm -f "$out/adopulse/app/appsettings.Development.json"
cp -R web/dist/. "$out/adopulse/app/wwwroot/"

echo "==> Publishing the mock Azure DevOps server for the demo"
dotnet publish src/AdoPulse.MockAdo -c Release -p:DebugType=none -p:DebugSymbols=false \
  -o "$out/mock/app" --nologo -v q
rm -f "$out/mock/app/appsettings.Development.json"

# Empty folders are kept by docker build only if they hold something.
touch "$out/adopulse/data/.keep" "$out/mock/demo/.keep"

echo "==> Staged in $out"
