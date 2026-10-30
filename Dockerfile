# syntax=docker/dockerfile:1.7

########################################
# STAGE 1 — BUILD
########################################
FROM mcr.microsoft.com/dotnet/sdk:8.0.425-jammy AS build

WORKDIR /src

########################################
# COPY ENTIRE SOURCE TREE
########################################
COPY . .

########################################
# VERIFY SDK
########################################
RUN set -eux; \
    echo "=== global.json ==="; \
    cat global.json; \
    echo "=== SELECTED SDK ==="; \
    dotnet --version; \
    echo "=== INSTALLED SDKS ==="; \
    dotnet --list-sdks

########################################
# RESTORE
########################################
RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    set -eux; \
    echo "=== RESTORE ==="; \
    dotnet restore \
      Agrovesto.Backend.InputFinancing.API/Agrovesto.Backend.InputFinancing.API.csproj

########################################
# PUBLISH
########################################
RUN --mount=type=cache,target=/root/.nuget/packages,sharing=locked \
    set -eux; \
    echo "=== PUBLISH ==="; \
    if dotnet publish \
      Agrovesto.Backend.InputFinancing.API/Agrovesto.Backend.InputFinancing.API.csproj \
      -c Release \
      -o /app/publish \
      --no-restore \
      --maxcpucount \
      /p:UseAppHost=false \
      /p:EnableSourceControlManagerQueries=false \
      /p:PublishTrimmed=false \
      /p:DebugType=None \
      /p:DebugSymbols=false \
      -v:normal \
      > /tmp/publish.log 2>&1; then \
      cat /tmp/publish.log; \
    else \
      rc=$?; \
      echo "=== PUBLISH ERRORS ==="; \
      grep -n -i -E -C 3 \
        'error CS|error NU|error MSB|error NETSDK|: error |Exception|license' \
        /tmp/publish.log || cat /tmp/publish.log; \
      exit "$rc"; \
    fi

########################################
# STAGE 2 — RUNTIME
########################################
FROM mcr.microsoft.com/dotnet/aspnet:8.0.31-jammy AS runtime

ARG COMMIT_SHA=unknown
ARG BUILD_VERSION=0.0.0
ARG BUILT_AT=unknown

ENV COMMIT_SHA=$COMMIT_SHA

LABEL org.opencontainers.image.title="input-api" \
      org.opencontainers.image.source="https://github.com/Agrovesto/input-as-a-service" \
      org.opencontainers.image.revision="$COMMIT_SHA" \
      org.opencontainers.image.version="$BUILD_VERSION" \
      org.opencontainers.image.created="$BUILT_AT"

########################################
# RUNTIME DEPENDENCIES
########################################
RUN apt-get update \
 && apt-get install -y --no-install-recommends \
      curl \
      ca-certificates \
 && rm -rf /var/lib/apt/lists/*

WORKDIR /app

########################################
# APPLICATION RUNTIME
#
# ASPNETCORE_URLS is intentionally NOT
# hard-coded here.
#
# docker-compose.app.yml injects:
#
#   blue  -> http://+:5013
#   green -> http://+:5014
#
########################################
ENV DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    DOTNET_PRINT_TELEMETRY_MESSAGE=true \
    DOTNET_GCConserveMemory=5 \
    DOTNET_GCHeapHardLimitPercent=75 \
    DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=6 \
    ASPNETCORE_FORWARDEDHEADERS_ENABLED=true

########################################
# COPY PUBLISHED APPLICATION
########################################
COPY --from=build /app/publish/ .

########################################
# LOG DIRECTORY
########################################
RUN mkdir -p /app/logs \
 && chown -R $APP_UID:$APP_UID /app/logs

########################################
# PORT
#
# No fixed EXPOSE is required because
# blue and green use different ports.
#
# Compose publishes:
#
#   blue  -> 127.0.0.1:5013:5013
#   green -> 127.0.0.1:5014:5014
#
########################################
HEALTHCHECK --interval=30s \
  --timeout=5s \
  --start-period=40s \
  --retries=3 \
  CMD curl --fail --silent http://127.0.0.1:5014/health/ready || exit 1
########################################
# NON-ROOT
########################################
USER $APP_UID

########################################
# START APPLICATION
########################################
ENTRYPOINT ["dotnet", "Agrovesto.Backend.InputFinancing.API.dll"]