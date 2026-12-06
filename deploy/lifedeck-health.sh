#!/usr/bin/env sh
set -eu

umask 077

ENV_FILE="${1:-/etc/lifedeck/lifedeck.env}"
STATE_DIR="${LIFEDECK_STATE_DIR:-/var/lib/lifedeck-deploy}"
DEPLOY_DIR="${LIFEDECK_DEPLOY_DIR:-/opt/lifedeck/deploy}"
CONTAINER_NAME="lifedeck-production-app"

if [ ! -r "$ENV_FILE" ]; then
    echo "LifeDeck environment file is not readable: $ENV_FILE" >&2
    exit 1
fi

# shellcheck disable=SC1090
. "$ENV_FILE"

: "${LIFEDECK_PORT:?LIFEDECK_PORT must be set in the external environment file}"

RECOVERY_ATTEMPTS="${LIFEDECK_HEALTH_RECOVERY_ATTEMPTS:-2}"
CHECK_ATTEMPTS="${LIFEDECK_HEALTH_CHECK_ATTEMPTS:-6}"
CHECK_INTERVAL_SECONDS="${LIFEDECK_HEALTH_INTERVAL_SECONDS:-5}"
CURL_CONNECT_TIMEOUT_SECONDS="${LIFEDECK_CONNECT_TIMEOUT_SECONDS:-3}"
CURL_MAX_TIME_SECONDS="${LIFEDECK_REQUEST_TIMEOUT_SECONDS:-8}"

for value in "$RECOVERY_ATTEMPTS" "$CHECK_ATTEMPTS" "$CHECK_INTERVAL_SECONDS" "$CURL_CONNECT_TIMEOUT_SECONDS" "$CURL_MAX_TIME_SECONDS"; do
    case "$value" in
        ''|*[!0-9]*|0)
            echo "Health-monitor numeric settings must be positive integers." >&2
            exit 1
            ;;
    esac
done

for command in docker curl flock grep; do
    command -v "$command" >/dev/null 2>&1 || {
        echo "Required command is missing: $command" >&2
        exit 1
    }
done

mkdir -p "$STATE_DIR"
chmod 0700 "$STATE_DIR"
exec 9>"$STATE_DIR/deploy.lock"
flock -n 9 || {
    echo "LifeDeck deployment is active; health recovery is deferred."
    exit 0
}

current_file="$STATE_DIR/current-image"
if [ ! -r "$current_file" ]; then
    echo "No verified LifeDeck deployment state exists yet." >&2
    exit 1
fi

current="$(cat "$current_file")"
if ! printf '%s\n' "$current" | grep -Eq '^ghcr\.io/hakanberat/lifedeck@sha256:[0-9a-f]{64}$'; then
    echo "Current LifeDeck deployment state is invalid." >&2
    exit 1
fi

compose_up() {
    LIFEDECK_IMAGE="$current" LIFEDECK_PORT="$LIFEDECK_PORT" \
        docker compose --project-name lifedeck-production \
        --file "$DEPLOY_DIR/compose.yaml" up --detach --no-build --remove-orphans
}

running_matches() {
    container_id="$(docker ps --all --quiet --filter "name=^/${CONTAINER_NAME}$")"
    [ -n "$container_id" ] || return 1
    expected_id="$(docker image inspect "$current" --format '{{.Id}}' 2>/dev/null)" || return 1
    running_id="$(docker inspect "$container_id" --format '{{.Image}}' 2>/dev/null)" || return 1
    [ "$running_id" = "$expected_id" ]
}

health_check() {
    curl --fail --silent --show-error \
        --connect-timeout "$CURL_CONNECT_TIMEOUT_SECONDS" \
        --max-time "$CURL_MAX_TIME_SECONDS" \
        "http://127.0.0.1:$LIFEDECK_PORT/healthz" >/dev/null
}

wait_for_health() {
    check=1
    while [ "$check" -le "$CHECK_ATTEMPTS" ]; do
        if running_matches && health_check; then
            return 0
        fi
        if [ "$check" -lt "$CHECK_ATTEMPTS" ]; then
            sleep "$CHECK_INTERVAL_SECONDS"
        fi
        check=$((check + 1))
    done
    return 1
}

if running_matches && health_check; then
    echo "LifeDeck health check passed."
    exit 0
fi

echo "LifeDeck is stopped, unhealthy, or running the wrong image; starting bounded recovery." >&2
recovery=1
while [ "$recovery" -le "$RECOVERY_ATTEMPTS" ]; do
    if compose_up && wait_for_health; then
        echo "LifeDeck health recovery succeeded on attempt $recovery."
        exit 0
    fi
    recovery=$((recovery + 1))
done

echo "LifeDeck health recovery failed after $RECOVERY_ATTEMPTS attempt(s)." >&2
exit 1
