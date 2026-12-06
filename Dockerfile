# syntax=docker/dockerfile:1.12
FROM mcr.microsoft.com/dotnet/sdk:10.0.404-noble AS build
WORKDIR /src

COPY . ./
RUN dotnet restore LifeDeck.csproj --locked-mode
RUN dotnet publish LifeDeck.csproj \
    --configuration Release \
    --no-restore \
    --output /out \
    /p:UseAppHost=false

FROM caddy:2.11.9-alpine AS runtime

RUN apk upgrade --no-cache

ARG BUILD_DATE
ARG VCS_REF
ARG VERSION=dev

LABEL org.opencontainers.image.title="LifeDeck" \
      org.opencontainers.image.description="Standalone LifeDeck Blazor WebAssembly PWA" \
      org.opencontainers.image.source="https://github.com/hakanberat/LifeDeck" \
      org.opencontainers.image.revision="${VCS_REF}" \
      org.opencontainers.image.version="${VERSION}" \
      org.opencontainers.image.created="${BUILD_DATE}"

RUN addgroup -S -g 10001 lifedeck \
    && adduser -S -D -H -u 10001 -G lifedeck lifedeck \
    && mkdir -p /srv /data /config \
    && chown -R 10001:10001 /srv /data /config

COPY --from=build --chown=10001:10001 /out/wwwroot/ /srv/
COPY --from=build --chown=10001:10001 /out/lifedeck-csp-hash.txt /etc/caddy/lifedeck-csp-hash.txt
COPY --chown=10001:10001 Caddyfile /etc/caddy/Caddyfile
COPY --chown=10001:10001 docker-entrypoint.sh /usr/local/bin/lifedeck-entrypoint
RUN chmod 0555 /usr/local/bin/lifedeck-entrypoint

USER 10001:10001
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD wget --no-verbose --tries=1 --spider http://127.0.0.1:8080/healthz || exit 1

ENTRYPOINT ["/usr/local/bin/lifedeck-entrypoint"]
