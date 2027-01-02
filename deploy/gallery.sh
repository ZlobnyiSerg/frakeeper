#!/bin/sh
set -eu
umask 077
case "${FRAKEEPER_S3_CONFIG:-}" in
    ""|/*) ;;
    *) export FRAKEEPER_S3_CONFIG="$PWD/$FRAKEEPER_S3_CONFIG" ;;
esac
case "${FRAKEEPER_CARD:-}" in
    ""|/*) ;;
    *) export FRAKEEPER_CARD="$PWD/$FRAKEEPER_CARD" ;;
esac
cd "$(dirname "$0")"
if [ "$#" -eq 0 ]; then
    if command -v podman >/dev/null 2>&1; then
        # Older podman-compose versions may start a stale image after a failed build.
        podman build -t localhost/frakeeper:gallery -f ../Containerfile \
            --build-arg "NUGET_SOURCE=${FRAKEEPER_NUGET_SOURCE:-https://api.nuget.org/v3/index.json}" ..
        podman build -t localhost/frakeeper-camera:local -f ftp/Containerfile ftp
        set -- up -d
    else
        set -- up -d --build
    fi
fi
mkdir -p .private sources/card
if [ ! -f .private/camera.env ]; then
    password=$(openssl rand -hex 12)
    printf 'CAMERA_PASSWORD=%s\n' "$password" > .private/camera.env
fi
if [ -z "${FRAKEEPER_S3_CONFIG:-}" ]; then
    if [ ! -f .private/objects.env ] && [ ! -f .private/archive.env ]; then
        access=$(openssl rand -hex 12)
        secret=$(openssl rand -hex 32)
        printf 'AWS_ACCESS_KEY_ID=%s\nAWS_SECRET_ACCESS_KEY=%s\nS3_BUCKET=frakeeper\n' \
            "$access" "$secret" > .private/objects.env
        cat > .private/archive.env <<EOF
Frakeeper__S3__Endpoint=http://seaweedfs:8333
Frakeeper__S3__AllowHttp=true
Frakeeper__S3__Region=us-east-1
Frakeeper__S3__Bucket=frakeeper
Frakeeper__S3__AccessKey=$access
Frakeeper__S3__SecretKey=$secret
EOF
    fi
    test -s .private/objects.env && test -s .private/archive.env || {
        echo 'Restore both private storage configuration files before starting.' >&2
        exit 1
    }
    set -- -f compose.seaweedfs.yaml "$@"
else
    test -s "$FRAKEEPER_S3_CONFIG" || { echo 'Missing S3 configuration file.' >&2; exit 1; }
    grep -q '^Frakeeper__S3__Endpoint=https://' "$FRAKEEPER_S3_CONFIG" || {
        echo 'Configure an HTTPS S3 endpoint before using an external bucket.' >&2
        exit 1
    }
fi
project=${FRAKEEPER_PROJECT:-frakeeper-gallery}
if command -v podman-compose >/dev/null 2>&1; then
    exec podman-compose -p "$project" -f compose.gallery.yaml "$@"
fi
if command -v podman >/dev/null 2>&1; then
    exec podman compose -p "$project" -f compose.gallery.yaml "$@"
fi
exec docker compose -p "$project" -f compose.gallery.yaml "$@"
