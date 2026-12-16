"""Verify published competitive evidence against current source and both language tables."""
import csv
import hashlib
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DOCS = ROOT / "docs"
MANIFEST = DOCS / "publication-evidence.json"


def product_digest():
    digest = hashlib.sha256()
    paths = [p for p in (ROOT / "src").rglob("*") if p.is_file()
             and not {"bin", "obj"}.intersection(p.relative_to(ROOT).parts)]
    paths += [ROOT / "global.json"]
    # Version-only changes must not invalidate measured runtime code.
    for path in sorted(paths, key=lambda p: p.relative_to(ROOT).as_posix()):
        digest.update(path.relative_to(ROOT).as_posix().encode() + b"\0")
        digest.update(hashlib.sha256(path.read_bytes().replace(b"\r\n", b"\n")).digest())
    props = (ROOT / "Directory.Build.props").read_text(encoding="utf-8")
    import re
    props = re.sub(r"<Version>[^<]+</Version>", "<Version>VERSION</Version>", props)
    digest.update(props.encode())
    return digest.hexdigest()


def check():
    manifest = json.loads(MANIFEST.read_text(encoding="utf-8"))
    if manifest["product_digest"] != product_digest():
        raise SystemExit("Publication evidence is stale: refresh benchmarks for current product sources.")
    for name, expected in manifest["files"].items():
        actual = hashlib.sha256((DOCS / name).read_bytes().replace(b"\r\n", b"\n")).hexdigest()
        if actual != expected:
            raise SystemExit(f"Publication evidence changed without review: {name}")
    with (DOCS / manifest["competitive_csv"]).open(encoding="utf-8", newline="") as stream:
        rows = list(csv.DictReader(stream))
    keys = {(r["profile"], r["method"]) for r in rows}
    if len(keys) != len(rows) or len(rows) < 114:
        raise SystemExit("Missing or duplicate competitive measurements.")
    print("Publication evidence source and document fingerprints verified.")


if __name__ == "__main__":
    check()
