#!/bin/sh
set -eu

hash_file="/etc/caddy/lifedeck-csp-hash.txt"

if [ ! -r "$hash_file" ]; then
    echo "Published import-map CSP hash is missing." >&2
    exit 1
fi

LIFEDECK_IMPORT_MAP_HASH="$(cat "$hash_file")"
case "$LIFEDECK_IMPORT_MAP_HASH" in
    "'sha256-"*"'") ;;
    *)
        echo "Published import-map CSP hash is invalid." >&2
        exit 1
        ;;
esac

export LIFEDECK_IMPORT_MAP_HASH
exec caddy run --config /etc/caddy/Caddyfile --adapter caddyfile
