# syntax=docker/dockerfile:1
#
# AdoPulse (F-075): the API and its web app on Microsoft's chiseled ASP.NET runtime (no shell, no package manager),
# running as a non-root user. The build context is artifacts/container/adopulse, made by deploy/container/build.sh in
# the dev container. Settings come from environment variables and Docker secrets (Secrets__Directory); the database
# and the Data Protection keys live in /data, the only folder it writes besides /tmp. See docs/INSTALL-DOCKER.md.

# Pinned by digest (the multi-platform index: amd64 and arm64). To update, take the new digest from
# `docker buildx imagetools inspect mcr.microsoft.com/dotnet/aspnet:<version>-noble-chiseled`.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.15-noble-chiseled@sha256:9ff147edbb811d8943cef69d05ede5b54f1420e90e3485e2a09150b7ebc0a832

WORKDIR /app
# The app's files belong to root, so the app user cannot change them; only /data is the app user's.
COPY app/ /app/
COPY --chown=1654:1654 data/ /data/

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    ConnectionStrings__AdoPulse="Data Source=/data/adopulse.db" \
    DataProtection__KeysPath=/data/keys \
    Auth__Mode=LocalAccounts

USER 1654
EXPOSE 8080
VOLUME ["/data"]

HEALTHCHECK --interval=30s --timeout=10s --start-period=30s --retries=3 \
  CMD ["dotnet", "/app/AdoPulse.Api.dll", "health"]

ENTRYPOINT ["dotnet", "/app/AdoPulse.Api.dll"]
