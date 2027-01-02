"""Pack a self-contained .NET publish for Apple Silicon. Python is used at build time only."""
from __future__ import annotations

import argparse
import hashlib
import io
import json
from pathlib import Path, PurePosixPath
import struct
import subprocess
import tarfile
import tempfile

EXIF = (
    "https://downloads.sourceforge.net/project/exiftool/Image-ExifTool-13.71.tar.gz",
    "1311af6c025f3bb998a73c874a29df5684e99b2aa2f6c6cac975fa5d287bff85",
)
FFMPEG = (
    "https://github.com/binmgr/ffmpeg/releases/download/v9.1/ffmpeg-darwin-arm64.tar.gz",
    # The v9.1 asset was rebuilt on 2027-01-01. Keep the previous verified cache usable.
    "66d6afb96fcced3c01dc7d67787d19601ad5c45a5a321404a5c6daaaf889d148",
    "998769eea460fd501057f0fd6f70121b0e8b3a8af81645d5cc0d44b30af2d9a1",
)
ROOT = Path(__file__).resolve().parent
NAME = "Frakeeper"


def fetch(bundle: tuple[str, ...], cache: Path) -> Path:
    url, *expected = bundle
    path = cache / url.rsplit("/", 1)[1]

    def verify(candidate: Path) -> None:
        with candidate.open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() not in expected:
                raise ValueError(f"Unexpected digest of {path.name}")

    if path.exists():
        verify(path)
    else:
        with tempfile.TemporaryDirectory(dir=cache) as folder:
            partial = Path(folder) / path.name
            subprocess.run(["curl", "-fsSL", "--proto", "=https", "--proto-redir", "=https",
                            "--max-time", "180", "--output", str(partial), url], check=True)
            verify(partial)
            partial.replace(path)
    return path


def verify_arm64(name: str, data: bytes, dependencies: set[str]) -> None:
    if data[:8] != bytes.fromhex("cffaedfe0c000001"):
        raise ValueError(f"{name} is not a thin arm64 Mach-O file")
    pos = 32
    for _ in range(struct.unpack_from("<I", data, 16)[0]):
        command, size = struct.unpack_from("<II", data, pos)
        if size < 8 or pos + size > len(data):
            raise ValueError(f"Invalid Mach-O command in {name}")
        if command in (0xC, 0x80000018, 0x8000001F, 0x80000023):
            start = pos + struct.unpack_from("<I", data, pos + 8)[0]
            dll = data[start:pos + size].split(b"\0")[0].decode("utf-8")
            system = dll.startswith(("/usr/lib/", "/System/Library/"))
            bundled = dll.startswith(("@rpath/", "@loader_path/")) and dll.split("/")[-1] in dependencies
            if not system and not bundled:
                raise ValueError(f"{name} depends on an external library: {dll}")
        pos += size


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("publish", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--cache", type=Path, default=Path("artifacts/packaging"))
    args = parser.parse_args()
    args.cache.mkdir(parents=True, exist_ok=True)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    ffmpeg, exif = (fetch(bundle, args.cache) for bundle in (FFMPEG, EXIF))
    runtime = json.loads((args.publish / "Frakeeper.Api.runtimeconfig.json").read_text(encoding="utf-8"))
    frameworks = {f["name"] for f in runtime["runtimeOptions"]["includedFrameworks"]}
    if not {"Microsoft.NETCore.App", "Microsoft.AspNetCore.App"} <= frameworks:
        raise ValueError("Publish self-contained before packaging")

    files = sorted(p for p in args.publish.rglob("*") if p.is_file() and p.suffix != ".pdb")
    allowed = {p.name for p in files}
    mandatory = {"Frakeeper.Api", "libhostfxr.dylib", "libcoreclr.dylib", "libvips.42.dylib", "libe_sqlite3.dylib"}
    if not mandatory <= allowed or not (args.publish / "wwwroot/index.html").is_file():
        raise ValueError("Missing .NET, native media dependencies or the web client")
    staging = args.output.with_suffix(".partial")
    with tarfile.open(staging, "w:gz", compresslevel=5) as out:
        def add(name: str, data: bytes, executable: bool = False):
            key = PurePosixPath(name)
            if key.is_absolute() or ".." in key.parts or "\\" in name:
                raise ValueError("Invalid archive member")
            info = tarfile.TarInfo(f"{NAME}/{name}")
            info.size = len(data)
            info.mode = 0o755 if executable else 0o644
            out.addfile(info, io.BytesIO(data))

        for path in files:
            if path.is_symlink() or path.suffix in {".sqlite", ".key", ".db", ".pfx", ".pem"}:
                raise ValueError("Use a fresh publish folder containing only application files")
            data = path.read_bytes()
            if path.name == "Frakeeper.Api" or path.suffix == ".dylib":
                verify_arm64(path.name, data, allowed)
            add("app/" + path.relative_to(args.publish).as_posix(), data, path.name == "Frakeeper.Api")

        with tarfile.open(ffmpeg, "r:gz") as src:
            for tool in ("ffmpeg", "ffprobe"):
                data = src.extractfile(tool).read()
                verify_arm64(tool, data, set())
                add("tools/" + tool, data, True)
        with tarfile.open(exif, "r:gz") as src:
            for member in src:
                if not member.isfile():
                    continue
                relative = PurePosixPath(member.name).relative_to("Image-ExifTool-13.71")
                if relative.parts[0] in {"exiftool", "lib", "README", "Changes"}:
                    add("tools/" + str(relative), src.extractfile(member).read(), str(relative) == "exiftool")
        add("Frakeeper.command", (ROOT / "Frakeeper.command").read_text(encoding="utf-8").encode(), True)
        add("README.md", (ROOT / "README.md").read_bytes())

    with tarfile.open(staging) as check:
        for path in ("app/Frakeeper.Api", "Frakeeper.command", "tools/exiftool", "tools/ffmpeg", "tools/ffprobe"):
            if check.getmember(f"{NAME}/{path}").mode != 0o755:
                raise ValueError("Missing executable bit")
        check.getmember(f"{NAME}/tools/lib/Image/ExifTool.pm")
    staging.replace(args.output)
    digest = hashlib.sha256(args.output.read_bytes()).hexdigest()
    args.output.with_name(args.output.name + ".sha256").write_text(
        f"{digest}  {args.output.name}\n", encoding="ascii", newline="\n")
    print(f"Verified package layout and arm64 headers. SHA-256 {digest}")


if __name__ == "__main__":
    main()
