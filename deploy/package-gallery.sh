#!/bin/sh
# Export the three tested Podman images. Never archive a working deployment directory.
set -eu
umask 077
cd "$(dirname "$0")/.."
web=localhost/frakeeper:gallery
ftp=localhost/frakeeper-camera:local
objects=$(awk '/image: docker.io\/chrislusf\/seaweedfs:/ {print $2}' deploy/compose.seaweedfs.yaml)
platform=$(podman image inspect "$web" --format '{{.Os}}-{{.Architecture}}')
for image in "$ftp" "$objects"; do
    test "$(podman image inspect "$image" --format '{{.Os}}-{{.Architecture}}')" = "$platform" || {
        echo 'All kit images must target the same platform.' >&2
        exit 1
    }
done
mkdir -p artifacts
name="Frakeeper-gallery-$platform"
file="$name.tar.gz"
test ! -e "artifacts/$file" || { echo "Move the existing $file before packaging." >&2; exit 1; }
stage=$(mktemp -d "$PWD/artifacts/.package.XXXXXXXX")
trap 'rm -rf "$stage"' EXIT
kit="$stage/$name"
mkdir -p "$kit/deploy/ftp"
cp deploy/compose.gallery.yaml deploy/compose.seaweedfs.yaml deploy/gallery.sh deploy/README.md "$kit/deploy/"
cp deploy/ftp/Containerfile deploy/ftp/server.py "$kit/deploy/ftp/"
podman save --multi-image-archive -o "$kit/images.tar" "$web" "$ftp" "$objects"
cat > "$kit/start.sh" <<'START'
#!/bin/sh
set -eu
cd "$(dirname "$0")"
podman load --input images.tar
exec ./deploy/gallery.sh up -d --no-build
START
chmod 755 "$kit/start.sh" "$kit/deploy/gallery.sh"
cat > "$kit/README.md" <<'README'
# Frakeeper gallery kit

1. Install Podman, a Compose provider and OpenSSL. On macOS, start the Podman machine.
2. Run `./start.sh` here to load the three images and start a fresh library. The images use the local Frakeeper tags and the bundled SeaweedFS tag.
3. Run `./deploy/gallery.sh exec -T archive cat /state/owner-password.txt` privately. Open http://127.0.0.1:5180/ on this computer.
4. Use `./deploy/gallery.sh stop` and `./deploy/gallery.sh start` to stop and resume the library. Keep the volumes and generated files under `deploy/.private/`.

See [configuration](deploy/README.md) for camera networking and guest galleries. With this archive always use `./start.sh` instead of a source build. The kit contains no credentials, user photos or previous catalogue. It is intended for local evaluation. Review distribution terms for the bundled third-party images before redistributing.
README
tar -czf "$stage/$file" -C "$stage" "$name"
mv "$stage/$file" "artifacts/$file"
cd artifacts
if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$file" > "$file.sha256"
else
    shasum -a 256 "$file" > "$file.sha256"
fi
cd ..
printf '%s\n' "artifacts/$file"
