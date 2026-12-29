"""Run isolated CPU helpers from a trusted checkout of Facet. No database or inference server."""
import ast
import json
import math
import sys
import time
from xml.etree import ElementTree as ET
from datetime import datetime
from pathlib import Path
from types import ModuleType

import numpy as np
import cv2
import imagehash
import psutil
from PIL import Image

source, inputs = map(Path, sys.argv[1:3])
# Skip package-level imports of unrelated optional neural networks.
sys.path.insert(0, str(source.resolve()))
for name in ("analyzers", "utils", "config", "processing"):
    package = ModuleType(name)
    package.__path__ = [str((source / name).resolve())]
    sys.modules[name] = package
from analyzers.technical import TechnicalAnalyzer


from processing.xmp_export import XmpRating, build_xmp
from utils.duplicate import _two_stage_union
from utils.file_types import find_raw_companions
from utils.sequence import DEFAULTS, _find_bracket_runs, exposure_value

# Run the pinned pure function without mounting the web API or opening its database.
router = "api/routers/burst_culling.py"
tree = ast.parse((source / router).read_text(encoding="utf-8"))
tree.body = [n for n in tree.body if isinstance(n, ast.FunctionDef) and n.name == "_auto_keep_split"]
assert len(tree.body) == 1
namespace = {}
exec(compile(tree, router, "exec"), namespace)
split = namespace["_auto_keep_split"]
cv2.setNumThreads(2)
ratings = []
for rating in (XmpRating(star_rating=5, is_kept=True), XmpRating(is_rejected=True)):
    root = ET.fromstring(build_xmp(rating))
    ratings.extend(int(n.attrib["{http://ns.adobe.com/xap/1.0/}Rating"]) for n in root.iter()
                   if "{http://ns.adobe.com/xap/1.0/}Rating" in n.attrib)
assert ratings == [5, -1]
scores = [{"path": str(i), "burst_score": s} for i, s in enumerate((8.5, 8.35, 6.0))]
kept = [len(split(scores, strict, floor)[0]) for strict, floor in ((100, 1), (90, 1), (100, 2))]
assert kept == [1, 2, 2]
brackets = {}
for group in ("LADDER", "FLAT"):
    records = []
    for path in sorted((inputs / "sequences").glob(group + "*.JPG")):
        with Image.open(path) as image:
            exif = image.getexif()
            fields = exif.get_ifd(34665)
            ev = exposure_value(fields[33437], fields[33434], fields[34855])
            stamp = datetime.strptime(fields[36867] + "." + fields[37521], "%Y:%m:%d %H:%M:%S.%f")
            records.append(dict(camera_model=exif[272], captured_at=stamp, ev=ev,
                                phash=str(imagehash.phash(image))))
    assert len(records) == 3
    brackets[group] = [len(r) for r in _find_bracket_runs(records, DEFAULTS)]
assert brackets == {"LADDER": [3], "FLAT": []}


def sharpness(path, mode):
    image = cv2.imread(str(path), mode)
    assert image is not None
    return TechnicalAnalyzer.get_sharpness_data(image)["raw_variance"]


controls = inputs / "controls"
first, card = [str(controls / d / "PAIR.JPG") for d in ("first", "card")]
companions = find_raw_companions([first, card])
assert companions == {first: "", card: "PAIR.ARW"}
assert companions == find_raw_companions([card, first])
variants = sorted((controls / "variant").glob("*.JPG"))
hashes = []
for path in variants:
    with Image.open(path) as image:
        hashes.append(int(str(imagehash.phash(image)), 16))
assert len(hashes) == 4
# Test a fixed pHash gate, no embedding vectors available.
union = _two_stage_union(np.array(hashes, dtype=np.uint64), None, None, 4, 6, 0.90)
visual_groups = len({union.find(i) for i in range(len(hashes))})

charts = inputs / "controls" / "focus"
winners = [max(sorted(charts.glob(f"CHART{i}*.JPG")),
               key=lambda p: sharpness(p, cv2.IMREAD_COLOR)).name for i in range(1, 4)]
result = {"bestByVariance": winners, "brackets": brackets, "keepCounts": kept, "xmpRatings": ratings}
result.update(rawBesideJpeg=[companions[first], companions[card]], variantGroupsAt4Bits=visual_groups)
if len(sys.argv) == 4:
    # Optional directory of isolated, authorized JPEG copies only. Never log per-file data.
    photos = sorted(Path(sys.argv[3]).glob("*.JPG"))
    times, values = [], []
    for _ in range(2):
        start = time.perf_counter()
        values.append([sharpness(p, cv2.IMREAD_REDUCED_COLOR_4) for p in photos])
        times.append(round(time.perf_counter() - start, 3))
    assert photos and values[0] == values[1] and all(map(math.isfinite, values[0]))
    result.update(count=len(photos), seconds=times, same=True)
mem = psutil.Process().memory_info()
result["peakWorkingSetBytes"] = getattr(mem, "peak_wset", None)
print(json.dumps(result, indent=2))
