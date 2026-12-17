#!/usr/bin/env bash
set +x
set -euo pipefail

: "${SISTERGAME_CI_ASSET_TOKEN:?A read-only token for the private CI asset repository is required}"
: "${SISTERGAME_CI_ASSET_ID:?Set the GitHub release asset ID}"
: "${SISTERGAME_CI_ASSET_SHA256:?Set the expected SHA-256 of the archive}"

if [[ ! "$SISTERGAME_CI_ASSET_ID" =~ ^[0-9]+$ || ! "$SISTERGAME_CI_ASSET_SHA256" =~ ^[[:xdigit:]]{64}$ ]]; then
    echo 'Invalid release asset ID or SHA-256.' >&2
    exit 1
fi

project_root="$(git rev-parse --show-toplevel)"
archive="$(mktemp)"
trap 'rm -f -- "$archive"' EXIT

printf 'header = "Authorization: Bearer %s"\n' "$SISTERGAME_CI_ASSET_TOKEN" |
    curl --config - --fail --silent --show-error --location --connect-timeout 20 --retry 2 \
        --header 'Accept: application/octet-stream' --output "$archive" \
        "https://api.github.com/repos/cushionA/sistergame-ci-assets/releases/assets/$SISTERGAME_CI_ASSET_ID"

printf '%s  %s\n' "${SISTERGAME_CI_ASSET_SHA256,,}" "$archive" | sha256sum --check --status
tar -xzf "$archive" -C "$project_root"
