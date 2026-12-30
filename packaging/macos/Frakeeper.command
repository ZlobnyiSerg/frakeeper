#!/bin/sh
set -eu
umask 077
here=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)
cd "$here/app"
export Frakeeper__Home="${Frakeeper__Home:-$HOME/Library/Application Support/Frakeeper}"
export Frakeeper__ExifTool="$here/tools/exiftool"
export Frakeeper__Ffmpeg="$here/tools/ffmpeg"
export Frakeeper__Ffprobe="$here/tools/ffprobe"
port="${FRAKEEPER_PORT:-5180}"
case "$port" in ''|*[!0-9]*) echo "FRAKEEPER_PORT must be a port number" >&2; exit 1 ;; esac
for tool in "$here/app/Frakeeper.Api" "$here/tools/exiftool" "$here/tools/ffmpeg" "$here/tools/ffprobe" /usr/bin/perl; do
  test -x "$tool" || { echo "Missing required executable: $tool" >&2; exit 1; }
done
"$Frakeeper__ExifTool" -config "" -ver >/dev/null
"$Frakeeper__Ffmpeg" -version >/dev/null
"$Frakeeper__Ffprobe" -version >/dev/null
printf 'Frakeeper  http://127.0.0.1:%s\nData  %s\n' "$port" "$Frakeeper__Home"
exec "$here/app/Frakeeper.Api" --urls "http://127.0.0.1:$port"
