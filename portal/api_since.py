"""Show verified StructuralView signature availability, without guessing missing history."""
from collections import defaultdict
import json
import re


def _symbols(folder):
    file = folder / "api-coverage.json"
    if not file.exists():
        return {}
    rows = json.loads(file.read_bytes()).get("symbols", [])
    # Invariants is documented alongside StructuralView but versioned independently.
    return {(row["package"], row["id"], row["signature"]): row["reference"]
            for row in rows if row["package"].split(".")[:2] == ["Immutive", "StructuralView"]}


def annotate(root, listing):
    """Annotate only staged HTML. Never modify release snapshots or coverage evidence."""
    latest = listing["latest"]
    if not latest:
        return
    stable = _symbols(root / "v" / latest)
    if not stable:
        return
    for version in listing["versions"]:
        if "-" in version:
            continue
        folder = root / "next" if version == "next" else root / "v" / version
        baseline = latest if version == "next" else version
        pages = defaultdict(dict)
        for key, reference in _symbols(folder).items():
            route, _, anchor = reference.partition("#")
            if not re.fullmatch(r"api/[a-z0-9-]+/", route):
                raise ValueError("Unsafe API reference")
            if version == "next" and key not in stable:
                label = (f"Signature not listed in v{baseline}", f"v{baseline} に同じ宣言なし")
            elif re.fullmatch(r"[1-9]\d*\.0\.0", baseline):
                label = (f"Since v{baseline} in this major", f"この系列では v{baseline} から")
            else:
                label = (f"Available in v{baseline}", f"v{baseline} で利用可能")
            pages[route][anchor] = label
        for route, labels in pages.items():
            for language, locale in enumerate(("", "ja")):
                path = folder / locale / route / "index.html"
                html = path.read_text(encoding="utf-8")
                html = re.sub(r'<small class="api-availability">[^<]*</small>', "", html)
                for anchor, pair in labels.items():
                    start = html.find(f'id="{anchor}"') if anchor else 0
                    pos = html.find('<pre class="api-signature">', start)
                    if start < 0 or pos < 0 or (anchor and "</section>" in html[start:pos]):
                        raise ValueError(f"Missing API signature: {path}#{anchor}")
                    html = html[:pos] + f'<small class="api-availability">{pair[language]}</small>' + html[pos:]
                path.write_text(html, encoding="utf-8")
