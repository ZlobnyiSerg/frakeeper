"""Check the published control set and Pelli projection. Never scan a private library."""
import hashlib
import json
import sys
from pathlib import Path

bench = Path(__file__).resolve().parent
manifest = json.loads((bench / "manifest.json").read_text(encoding="utf-8"))
sample = json.loads((bench / "sample-output.json").read_text(encoding="utf-8"))


def require(condition, message):
    if not condition:
        raise ValueError(message)


def entries(key):
    rows = manifest[key]
    digests = {row["name"]: row["sha256"] for row in rows}
    require(len(digests) == len(rows), f"{key}: repeated path")
    for path, digest in digests.items():
        require(not Path(path).is_absolute() and ".." not in Path(path).parts, path)
        require(len(digest) == 64 and len(bytes.fromhex(digest)) == 32, path)
    if len(sys.argv) == 2:
        root = Path(sys.argv[1]) / key
        require(root.is_dir() and not root.is_symlink(), key)
        actual = {p.relative_to(root).as_posix() for p in root.rglob("*") if p.is_file()}
        require(actual == set(digests), f"{key}: unexpected or missing files")
        for row in rows:
            path = root / row["name"]
            require(path.resolve().is_relative_to(root.resolve()), row["name"])
            if "bytes" in row:
                require(path.stat().st_size == row["bytes"], row["name"])
            with path.open("rb") as stream:
                sha = hashlib.file_digest(stream, "sha256").hexdigest()
            require(sha == row["sha256"], row["name"])
    return digests


require(len(sys.argv) <= 2, "Usage: python verify.py [fixture-root]")
files = entries("controls")
sequences = entries("sequences")
require(len(files) == 23 and len(set(files.values())) == 21, "control counts")
require(len(sequences) == len(set(sequences.values())) == 6, "sequence counts")
require(files["first/PAIR.JPG"] == files["card/PAIR.JPG"], "A02")
require(files["variant/ORIGINAL.JPG"] == files["variant/REPEAT.JPG"], "A08")
require(files["edge/one/SAME.JPG"] != files["edge/two/SAME.JPG"], "A03")
for group in ("LADDER", "FLAT"):
    expected = [0, -1, 1] if group == "LADDER" else [0, 0, 0]
    require([r["ev"] for r in manifest["sequences"] if r["name"].startswith(group)] == expected, group)
for group in ("focus", "variant"):
    expected = {p.split("/")[1] for p in files if p.startswith(group + "/")}
    actual = [p["fileName"] for p in sample[group]]
    require(len(actual) == len(expected) and set(actual) == expected, group)
card = sample["card"]
require(len(card) == 1 and card[0]["hasJpeg"] and card[0]["hasRaw"], "card")
focus = {p["fileName"]: p["assessment"] for p in sample["focus"]}
hits = 0
for case in manifest["reference"]:
    names = case["group"]
    require(len({focus[n]["groupId"] for n in names}) == 1, "group split")
    require(sorted(focus[n]["groupRank"] for n in names) == [0, 1, 2], "rank")
    picks = [n for n in names if focus[n]["verdict"] == "keep"]
    require(len(picks) == 1, "pick count")
    hits += picks[0] in case["acceptable"]
false_exact = sum("exactDuplicate" in a["reasons"] for a in focus.values())
require(hits == 1 and false_exact == 5, "published Pelli Standard observations changed")
mode = "with file hashes" if len(sys.argv) == 2 else "metadata only"
print(f"Verified 29 controls ({mode}). Standard: {hits}/3 sharp targets, {false_exact} false exact labels.")
