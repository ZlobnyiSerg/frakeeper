"""Exercise the macOS download cache without fetching or executing binaries."""
import hashlib
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "packaging/macos"))
import pack


class DownloadTests(unittest.TestCase):
    def test_only_verified_downloads_enter_the_cache(self):
        data = b"complete"
        bundle = ("https://example.invalid/tools.tar.gz", hashlib.sha256(data).hexdigest())

        def download(args, check):
            output = Path(args[args.index("--output") + 1])
            output.write_bytes(next(responses))
            if output.stat().st_size == 0:
                raise subprocess.CalledProcessError(18, "curl")

        responses = iter([b"", b"corrupt", data])
        with tempfile.TemporaryDirectory() as folder, patch.object(pack.subprocess, "run", download):
            cache = Path(folder)
            with self.assertRaises(subprocess.CalledProcessError):
                pack.fetch(bundle, cache)
            self.assertEqual(list(cache.iterdir()), [])
            with self.assertRaises(ValueError):
                pack.fetch(bundle, cache)
            self.assertEqual(list(cache.iterdir()), [])
            path = pack.fetch(bundle, cache)
            self.assertEqual(path.read_bytes(), data)
            self.assertEqual(pack.fetch(bundle, cache), path)
            path.write_bytes(b"changed")
            with self.assertRaises(ValueError):
                pack.fetch(bundle, cache)


if __name__ == "__main__":
    unittest.main()
