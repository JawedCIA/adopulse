# syntax=docker/dockerfile:1
#
# AdoPulse dev toolchain (F-004): .NET SDK, Node, and gitleaks in one image.
# Build and test run in this container; the host only needs Docker and git.
#
#   docker compose -f compose.dev.yaml run --rm dev ./verify.sh
#
# Every tool version is declared exactly once, below. When you bump a version,
# update its checksums from the official release files in the same change.
# The image copies nothing from the repository: the source is bind-mounted at /src.

ARG DOTNET_SDK_VERSION=10.0.404

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_SDK_VERSION}-noble

# Node.js LTS. Checksums from https://nodejs.org/dist/v<version>/SHASUMS256.txt
ARG NODE_VERSION=26.13.1
ARG NODE_SHA256_AMD64=518674de2b621728a5e4486f5fb3b7d2900bb3cc4aa97969edaa463db99f9778
ARG NODE_SHA256_ARM64=80a330b35415382878df18d41afbd106ea89bfb3be0087d6608e289a14c5cc7d

# gitleaks. Checksums from the gitleaks_<version>_checksums.txt release asset
ARG GITLEAKS_VERSION=8.30.1
ARG GITLEAKS_SHA256_AMD64=551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb
ARG GITLEAKS_SHA256_ARM64=e4a487ee7ccd7d3a7f7ec08657610aa3606637dab924210b3aee62570fb4b080

ARG TARGETARCH

SHELL ["/bin/bash", "-o", "pipefail", "-c"]

RUN case "${TARGETARCH:-amd64}" in \
      amd64) node_arch=x64;   node_sha="${NODE_SHA256_AMD64}"; gl_arch=x64;   gl_sha="${GITLEAKS_SHA256_AMD64}" ;; \
      arm64) node_arch=arm64; node_sha="${NODE_SHA256_ARM64}"; gl_arch=arm64; gl_sha="${GITLEAKS_SHA256_ARM64}" ;; \
      *) echo "unsupported architecture: ${TARGETARCH}" >&2; exit 1 ;; \
    esac \
 && curl -fsSL --proto '=https' --tlsv1.2 -o /tmp/node.tar.gz \
      "https://nodejs.org/dist/v${NODE_VERSION}/node-v${NODE_VERSION}-linux-${node_arch}.tar.gz" \
 && echo "${node_sha}  /tmp/node.tar.gz" | sha256sum -c - \
 && tar -xzf /tmp/node.tar.gz -C /usr/local --strip-components=1 --no-same-owner \
      --exclude=CHANGELOG.md --exclude=README.md --exclude=LICENSE \
 && curl -fsSL --proto '=https' --tlsv1.2 -o /tmp/gitleaks.tar.gz \
      "https://github.com/gitleaks/gitleaks/releases/download/v${GITLEAKS_VERSION}/gitleaks_${GITLEAKS_VERSION}_linux_${gl_arch}.tar.gz" \
 && echo "${gl_sha}  /tmp/gitleaks.tar.gz" | sha256sum -c - \
 && tar -xzf /tmp/gitleaks.tar.gz -C /usr/local/bin --no-same-owner gitleaks \
 && rm -f /tmp/node.tar.gz /tmp/gitleaks.tar.gz \
 && node --version && npm --version && gitleaks version

# The bind-mounted repo is owned by the host user, so git (and gitleaks) must trust it.
# Mount points for the named volumes are created here, owned by the non-root user,
# so Docker initializes each new volume with that ownership.
RUN git config --system --add safe.directory /src \
 && mkdir -p /src/web/node_modules /home/app/.nuget/packages /home/app/.npm /home/app/artifacts \
 && chown -R app:app /src /home/app

# No telemetry or update checks (the product targets air-gapped networks).
# .NET build output goes to the artifacts volume instead of bin/ and obj/ in the
# working tree (MSBuild reads environment variables as properties).
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    NUGET_PACKAGES=/home/app/.nuget/packages \
    UseArtifactsOutput=true \
    ArtifactsPath=/home/app/artifacts \
    npm_config_cache=/home/app/.npm \
    npm_config_update_notifier=false \
    npm_config_fund=false

USER app
WORKDIR /src
CMD ["bash"]
