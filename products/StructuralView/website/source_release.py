"""Apply release metadata to a private copy of a checked, source-referenced site."""
from hashlib import sha256
from html import escape
from pathlib import Path
import re
from zipfile import ZipFile

from branding import brand, products
from releases import read_json, version_notice, write_json


def fingerprint(path):
    return sha256(path.read_bytes()).hexdigest()[:16]


def label(site, version, sha):
    info = read_json(site / "site.json")
    coverage = read_json(site / "api-coverage.json")
    if (info["version"] != "next" or info["sha"] != sha or "invariants" in info
            or coverage["version"] != "next" or coverage["revision"] != sha):
        raise ValueError("Expected source and API evidence from the same development build")
    write_json(site / "site.json", dict(info, version=version, sourceVersion="next"))
    assets = ("versions.js", "api-coverage.json", "sample.zip")
    previous = {name: fingerprint(site / name) for name in assets}
    # A tag can predate the preview selector. Preserve the exact runtime, API and product sources.
    (site / "versions.js").write_bytes(Path(__file__).with_name("versions.js").read_bytes())
    write_json(site / "api-coverage.json", dict(coverage, version=version))
    sample = site / "sample.zip"
    with ZipFile(sample) as source, ZipFile(sample.with_suffix(".tmp"), "w") as target:
        for entry in source.infolist():
            data = source.read(entry)
            if entry.filename in ("README.md", "README.ja.md"):
                heading = "# StructuralView · next\n".encode()
                if not data.startswith(heading):
                    raise ValueError("Expected the source sample README")
                data = f"# StructuralView · {version}\n".encode() + data[len(heading):]
            target.writestr(entry, data)
    sample.with_suffix(".tmp").replace(sample)
    current = {name: fingerprint(site / name) for name in assets}
    for path in site.rglob("index.html"):
        html = path.read_text(encoding="utf-8")
        lang = "ja" if path.relative_to(site).parts[0] == "ja" else "en"
        note = version_notice(version, lang)
        notice = f'<aside id="version-note">{escape(note)}</aside>' if note else '<aside id="version-note" hidden></aside>'
        # Replace only the version controls. Unexpected historical layouts must be reviewed.
        for pattern, replacement in (
            ('data-version="next"', f'data-version="{version}"'),
            (r'(<select id="version"[^>]*><option>)[^<]*(</option></select>)', rf'\g<1>{version}\g<2>'),
            (r'<aside id="version-note"[^>]*>.*?</aside>', notice),
            (r'<details class="switcher">.*?</details>', brand.switcher(lang, products(lang))),
        ):
            html, count = re.subn(pattern, replacement, html)
            if count != 1:
                raise ValueError(f"{path}: missing or ambiguous release control {pattern}")
        for name, digest in previous.items():
            html = html.replace(f"{name}?rev={digest}", f"{name}?rev={current[name]}")
        path.write_text(html, encoding="utf-8")
