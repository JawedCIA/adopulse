# syntax=docker/dockerfile:1
#
# The demo's simulated Azure DevOps Server (F-075), for trying AdoPulse without a real server. Never part of the
# AdoPulse image. The build context is artifacts/container/mock, made by deploy/container/build.sh in the dev
# container. `demo-init` makes the demo's throwaway certificates and secrets in /demo; the server then serves HTTPS
# with them. See compose.demo.yaml and docs/INSTALL-DOCKER.md.

# Pinned by digest, the same runtime image as deploy/container/Dockerfile.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-noble-chiseled@sha256:9ff147edbb811d8943cef69d05ede5b54f1420e90e3485e2a09150b7ebc0a832

WORKDIR /app
COPY app/ /app/
COPY --chown=1654:1654 demo/ /demo/

ENV ASPNETCORE_ENVIRONMENT=Production

USER 1654
EXPOSE 8443

ENTRYPOINT ["dotnet", "/app/AdoPulse.MockAdo.dll"]
