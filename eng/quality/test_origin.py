"""製品に固定した共通ファイルをオフラインで検査する。正本との照合は組織側の監査で行う。"""
import hashlib
import json
from pathlib import Path
import re
import unittest


FILES = ("report.py", "schema.json", "test_report.py", "test_origin.py")


def unique_fields(pairs):
    fields = dict(pairs)
    if len(fields) != len(pairs):
        raise ValueError("Duplicate key in origin.json")
    return fields


def read_file(path):
    if path.is_symlink() or not path.is_file():
        raise ValueError(f"Expected a regular file: {path.name}")
    # Git for Windows の checkout による CRLF だけを正規化する。
    return path.read_bytes().replace(b"\r\n", b"\n")


def check_origin(directory):
    if directory.is_symlink():
        raise ValueError("Unexpected symlink for the quality directory")
    raw = read_file(directory / "origin.json")
    origin = json.loads(raw.decode("utf-8"), object_pairs_hook=unique_fields)
    if not isinstance(origin, dict) or set(origin) != {"commit", "files"}:
        raise ValueError("Unexpected origin.json fields")
    if not isinstance(origin["commit"], str) or not re.fullmatch("[0-9a-f]{40}", origin["commit"]):
        raise ValueError("Expected a full Immutive/.github commit")
    files = origin["files"]
    if not isinstance(files, dict) or set(files) != set(FILES):
        raise ValueError("Unexpected set of shared quality files in origin.json")
    for name in FILES:
        digest = hashlib.sha256(read_file(directory / name)).hexdigest()
        if files[name] != digest:
            raise ValueError(f"{name} differs from origin.json. Sync the shared quality files.")


class QualityOriginTests(unittest.TestCase):
    def test_pinned_quality_files(self):
        check_origin(Path(__file__).parent)


if __name__ == "__main__":
    unittest.main()
