#!/usr/bin/env sh
set -eu

umask 077

ENV_FILE="${1:-/etc/lifedeck/lifedeck.env}"
STATE_DIR="${LIFEDECK_STATE_DIR:-/var/lib/lifedeck-deploy}"
DEPLOY_DIR="${LIFEDECK_DEPLOY_DIR:-/opt/lifedeck/deploy}"
SOURCE_IMAGE="ghcr.io/hakanberat/lifedeck"
SOURCE_REPOSITORY="hakanberat/LifeDeck"
SOURCE_WORKFLOW="hakanberat/LifeDeck/.github/workflows/ci.yml"
CONTAINER_NAME="lifedeck-production-app"

if [ ! -r "$ENV_FILE" ]; then
    echo "LifeDeck environment file is not readable: $ENV_FILE" >&2
    exit 1
fi

# shellcheck disable=SC1090
. "$ENV_FILE"

: "${LIFEDECK_PORT:?LIFEDECK_PORT must be set in the external environment file}"
: "${GH_TOKEN:?GH_TOKEN must be injected through the external environment file}"
: "${GHCR_USERNAME:?GHCR_USERNAME must be injected through the external environment file}"

export GH_TOKEN
GHCR_TOKEN="${GHCR_TOKEN:-$GH_TOKEN}"

HEALTH_ATTEMPTS="${LIFEDECK_HEALTH_ATTEMPTS:-12}"
HEALTH_INTERVAL_SECONDS="${LIFEDECK_HEALTH_INTERVAL_SECONDS:-5}"
CURL_CONNECT_TIMEOUT_SECONDS="${LIFEDECK_CONNECT_TIMEOUT_SECONDS:-3}"
CURL_MAX_TIME_SECONDS="${LIFEDECK_REQUEST_TIMEOUT_SECONDS:-8}"
NETWORK_TIMEOUT_SECONDS="${LIFEDECK_NETWORK_TIMEOUT_SECONDS:-180}"
SCAN_TIMEOUT_SECONDS="${LIFEDECK_SCAN_TIMEOUT_SECONDS:-600}"

require_positive_integer() {
    name="$1"
    value="$2"
    case "$value" in
        ''|*[!0-9]*|0)
            echo "$name must be a positive integer." >&2
            exit 1
            ;;
    esac
}

require_positive_integer LIFEDECK_HEALTH_ATTEMPTS "$HEALTH_ATTEMPTS"
require_positive_integer LIFEDECK_HEALTH_INTERVAL_SECONDS "$HEALTH_INTERVAL_SECONDS"
require_positive_integer LIFEDECK_CONNECT_TIMEOUT_SECONDS "$CURL_CONNECT_TIMEOUT_SECONDS"
require_positive_integer LIFEDECK_REQUEST_TIMEOUT_SECONDS "$CURL_MAX_TIME_SECONDS"
require_positive_integer LIFEDECK_NETWORK_TIMEOUT_SECONDS "$NETWORK_TIMEOUT_SECONDS"
require_positive_integer LIFEDECK_SCAN_TIMEOUT_SECONDS "$SCAN_TIMEOUT_SECONDS"

for command in docker gh trivy curl flock grep mktemp mv timeout; do
    command -v "$command" >/dev/null 2>&1 || {
        echo "Required command is missing: $command" >&2
        exit 1
    }
done

mkdir -p "$STATE_DIR"
chmod 0700 "$STATE_DIR"
GH_CONFIG_DIR="${GH_CONFIG_DIR:-$STATE_DIR/gh}"
DOCKER_CONFIG="${DOCKER_CONFIG:-$STATE_DIR/docker}"
TRIVY_CACHE_DIR="${TRIVY_CACHE_DIR:-$STATE_DIR/trivy-cache}"
export GH_CONFIG_DIR DOCKER_CONFIG TRIVY_CACHE_DIR
mkdir -p "$GH_CONFIG_DIR" "$DOCKER_CONFIG" "$TRIVY_CACHE_DIR"
chmod 0700 "$GH_CONFIG_DIR" "$DOCKER_CONFIG" "$TRIVY_CACHE_DIR"
exec 9>"$STATE_DIR/deploy.lock"
flock -n 9 || {
    echo "Another LifeDeck deployment or recovery operation is running."
    exit 0
}

current_file="$STATE_DIR/current-image"
previous_file="$STATE_DIR/previous-image"
rejected_file="$STATE_DIR/rejected-image"
candidate=""
previous=""
replacement_started=0
completed=0

valid_digest() {
    printf '%s\n' "$1" | grep -Eq '^sha256:[0-9a-f]{64}$'
}

valid_image_reference() {
    printf '%s\n' "$1" | grep -Eq '^ghcr\.io/hakanberat/lifedeck@sha256:[0-9a-f]{64}$'
}

write_state() {
    destination="$1"
    value="$2"
    temporary="$(mktemp "$STATE_DIR/.state.XXXXXX")"
    printf '%s\n' "$value" >"$temporary"
    chmod 0600 "$temporary"
    mv -f "$temporary" "$destination"
}

read_state() {
    state_file="$1"
    if [ ! -r "$state_file" ]; then
        return 0
    fi

    state_value="$(cat "$state_file")"
    if ! valid_image_reference "$state_value"; then
        echo "Invalid deployment state in $state_file" >&2
        return 1
    fi

    printf '%s\n' "$state_value"
}

compose_up() {
    image="$1"
    LIFEDECK_IMAGE="$image" LIFEDECK_PORT="$LIFEDECK_PORT" \
        docker compose --project-name lifedeck-production \
        --file "$DEPLOY_DIR/compose.yaml" up --detach --no-build --remove-orphans
}

remove_lifedeck_container() {
    image="$1"
    LIFEDECK_IMAGE="$image" LIFEDECK_PORT="$LIFEDECK_PORT" \
        docker compose --project-name lifedeck-production \
        --file "$DEPLOY_DIR/compose.yaml" rm --stop --force app
}

running_matches() {
    image="$1"
    container_id="$(docker ps --all --quiet --filter "name=^/${CONTAINER_NAME}$")"
    [ -n "$container_id" ] || return 1

    expected_id="$(docker image inspect "$image" --format '{{.Id}}' 2>/dev/null)" || return 1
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
    attempt=1
    while [ "$attempt" -le "$HEALTH_ATTEMPTS" ]; do
        if health_check; then
            return 0
        fi
        if [ "$attempt" -lt "$HEALTH_ATTEMPTS" ]; then
            sleep "$HEALTH_INTERVAL_SECONDS"
        fi
        attempt=$((attempt + 1))
    done
    return 1
}

rollback() {
    if [ -n "$previous" ]; then
        echo "Restoring the previous verified LifeDeck image: $previous" >&2
        if ! compose_up "$previous"; then
            echo "ROLLBACK FAILED: Docker Compose could not restore the previous image." >&2
            return 1
        fi
        if ! running_matches "$previous"; then
            echo "ROLLBACK FAILED: the running container does not match the previous image." >&2
            return 1
        fi
        if ! wait_for_health; then
            echo "ROLLBACK FAILED: the restored previous image is not healthy." >&2
            return 1
        fi
        echo "Rollback completed and the previous image is healthy." >&2
        return 0
    fi

    echo "First deployment failed; removing only the failed LifeDeck container." >&2
    if ! remove_lifedeck_container "$candidate"; then
        echo "CLEANUP FAILED: the failed first-deployment container could not be removed." >&2
        return 1
    fi
    return 0
}

reject_and_rollback() {
    reason="$1"
    echo "Candidate rejected: $reason" >&2
    write_state "$rejected_file" "$candidate"
    if ! rollback; then
        echo "LifeDeck replacement and rollback both failed; manual recovery is required." >&2
        exit 1
    fi
    exit 1
}

on_interrupt() {
    trap - HUP INT TERM
    echo "LifeDeck deployment was interrupted." >&2
    if [ "$replacement_started" -eq 1 ] && [ "$completed" -eq 0 ]; then
        if ! rollback; then
            echo "Interrupted deployment rollback failed; manual recovery is required." >&2
        fi
    fi
    exit 130
}

trap on_interrupt HUP INT TERM

if ! printf '%s' "$GHCR_TOKEN" | timeout "$NETWORK_TIMEOUT_SECONDS" \
    docker login ghcr.io --username "$GHCR_USERNAME" --password-stdin >/dev/null; then
    echo "Unable to authenticate to GHCR with the externally supplied credentials." >&2
    exit 1
fi

if ! candidate_digest="$(timeout "$NETWORK_TIMEOUT_SECONDS" docker buildx imagetools inspect "$SOURCE_IMAGE:main" --format '{{.Manifest.Digest}}')"; then
    echo "Unable to resolve the LifeDeck main image digest." >&2
    exit 1
fi
if ! valid_digest "$candidate_digest"; then
    echo "Registry returned an invalid image digest: $candidate_digest" >&2
    exit 1
fi
candidate="$SOURCE_IMAGE@$candidate_digest"

current="$(read_state "$current_file")" || exit 1
if [ "$current" = "$candidate" ]; then
    if running_matches "$current" && health_check; then
        echo "The verified LifeDeck candidate is already running and healthy."
        exit 0
    fi

    echo "The current digest matches but the container is stopped, unhealthy, or incorrect; attempting bounded recovery." >&2
    if compose_up "$current" && running_matches "$current" && wait_for_health; then
        echo "The current verified LifeDeck image was recovered successfully."
        exit 0
    fi
    echo "Current LifeDeck recovery failed; the independent health monitor will continue reporting the failure." >&2
    exit 1
fi

rejected="$(read_state "$rejected_file")" || exit 1
if [ "$rejected" = "$candidate" ]; then
    echo "Skipping previously rejected LifeDeck candidate: $candidate" >&2
    exit 0
fi

if ! timeout "$NETWORK_TIMEOUT_SECONDS" docker pull "$candidate"; then
    echo "Unable to pull the candidate image; current deployment was not changed." >&2
    exit 1
fi

candidate_commit="$(docker image inspect "$candidate" --format '{{ index .Config.Labels "org.opencontainers.image.revision" }}' 2>/dev/null || true)"
if ! printf '%s\n' "$candidate_commit" | grep -Eq '^[0-9a-f]{40}$'; then
    echo "Candidate image has an invalid source revision label." >&2
    exit 1
fi
candidate_source="$(docker image inspect "$candidate" --format '{{ index .Config.Labels "org.opencontainers.image.source" }}' 2>/dev/null || true)"
if [ "$candidate_source" != "https://github.com/$SOURCE_REPOSITORY" ]; then
    echo "Candidate image has an unexpected source repository label." >&2
    exit 1
fi

if ! successful_runs="$(timeout "$NETWORK_TIMEOUT_SECONDS" gh run list \
    --repo "$SOURCE_REPOSITORY" \
    --workflow ci.yml \
    --commit "$candidate_commit" \
    --branch main \
    --event push \
    --status success \
    --limit 10 \
    --json databaseId \
    --jq 'length')"; then
    echo "Unable to verify the candidate's GitHub Actions run." >&2
    exit 1
fi
if [ "$successful_runs" -lt 1 ]; then
    echo "Candidate does not have a completed successful trusted main-branch CI run yet." >&2
    exit 1
fi

if ! timeout "$NETWORK_TIMEOUT_SECONDS" gh attestation verify "oci://$candidate" \
    --repo "$SOURCE_REPOSITORY" \
    --signer-workflow "$SOURCE_WORKFLOW" \
    --source-ref refs/heads/main \
    --source-digest "$candidate_commit" \
    --deny-self-hosted-runners; then
    echo "Candidate provenance verification failed; current deployment was not changed." >&2
    exit 1
fi

if ! timeout "$SCAN_TIMEOUT_SECONDS" trivy image \
    --exit-code 1 \
    --severity CRITICAL \
    --scanners vuln \
    --ignore-unfixed=false \
    "$candidate"; then
    echo "Candidate failed the complete CRITICAL vulnerability gate or the scan could not complete." >&2
    exit 1
fi

previous="$current"
old_previous="$(read_state "$previous_file")" || exit 1
replacement_started=1

if ! compose_up "$candidate"; then
    reject_and_rollback "Docker Compose startup failed."
fi
if ! running_matches "$candidate"; then
    reject_and_rollback "the running container does not match the intended candidate image."
fi
if ! wait_for_health; then
    reject_and_rollback "the candidate did not become healthy before the bounded timeout."
fi

if [ -n "$previous" ] && [ "$previous" != "$candidate" ]; then
    write_state "$previous_file" "$previous"
fi
write_state "$current_file" "$candidate"
rm -f "$rejected_file"

completed=1
replacement_started=0

if [ -n "$old_previous" ] && [ "$old_previous" != "$candidate" ] && [ "$old_previous" != "$previous" ]; then
    docker image rm "$old_previous" >/dev/null 2>&1 || true
fi

echo "LifeDeck deployment verified: $candidate"
