"""Loopback-only check for the gallery kit with empty, disposable volumes."""
import ftplib
from hashlib import sha256
from http.cookiejar import CookieJar
from io import BytesIO
import json
import os
from pathlib import Path
import time
from urllib.request import build_opener, HTTPCookieProcessor, ProxyHandler, Request

if os.environ.get("FRAKEEPER_TEST_LIBRARY") != "isolated":
    raise SystemExit("Use a fresh disposable gallery with FRAKEEPER_TEST_LIBRARY=isolated.")
base = f"http://127.0.0.1:{int(os.environ.get('FRAKEEPER_PORT', '5180'))}/api/"
http = build_opener(ProxyHandler({}), HTTPCookieProcessor(CookieJar()))
csrf = ""


def api(path, payload=None):
    req = Request(base + path, headers={"Content-Type": "application/json", "X-CSRF-Token": csrf},
                  data=json.dumps(payload).encode() if payload is not None else None)
    with http.open(req, timeout=30) as response:
        return json.load(response)


csrf = api("session")["csrfToken"]
csrf = api("session", {"password": os.environ["FRAKEEPER_TEST_PASSWORD"]})["csrfToken"]
assert api("stats")["files"] == 0
source = next(s for s in api("sources") if s["id"] == "ftp")
assert source["watching"] and source["mode"] == "Copy" and source["copyToS3"] and not source["allowMove"]
controls = Path(os.environ["FRAKEEPER_BENCH"]) / "controls" / "focus"
first, second = [(controls / f"CHART1{i}.JPG").read_bytes() for i in [1, 2]]
with ftplib.FTP(timeout=30) as ftp:
    ftp.connect("127.0.0.1", 2121)
    ftp.login("camera", os.environ["FRAKEEPER_CAMERA_PASSWORD"])
    ftp.set_pasv(True)
    ftp.voidcmd("TYPE I")
    with ftp.transfercmd("STOR INTERRUPTED.JPG") as data:
        data.sendall(first[:1000])
        time.sleep(7)
        plan = api("imports/preview", {"sourceId": "ftp", "mode": "Copy"})
        assert all(item["action"] == "Skip" for item in plan["items"])
        assert api("stats")["files"] == 0
        ftp.putcmd("ABOR")
        assert ftp.getline().startswith("426")
        assert ftp.getline().startswith("226")
    assert not ftp.nlst()
    for payload in [first, first, second]:
        ftp.storbinary("STOR IMAGE.JPG", BytesIO(payload))
    assert len(ftp.nlst()) == 3

deadline = time.monotonic() + 90
while time.monotonic() < deadline:
    stats = api("stats")
    if stats["failed"]:
        raise RuntimeError([i["code"] for b in api("imports") for i in api(f"imports/{b['id']}")["issues"]])
    if stats["files"] == 2 and not stats["pending"] and stats["duplicates"] == 1:
        break
    time.sleep(1)
else:
    raise TimeoutError("The camera batch did not finish")
shots = api("captures")["items"]
assert len(shots) == 2 and all(s["hasPreview"] for s in shots)
digests = set()
for shot in shots:
    asset = api(f"captures/{shot['id']}")["assets"][0]
    assert asset["sourceId"] == "s3" and asset["managed"] and asset["available"]
    with http.open(base + f"media/{shot['assetId']}/original", timeout=30) as response:
        digests.add(sha256(response.read()).digest())
assert digests == {sha256(first).digest(), sha256(second).digest()}
print("Verified passive FTP, aborted transfer, collision, automatic Copy, one duplicate and two originals.")
