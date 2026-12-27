"""Show verified StructuralView signature availability, without guessing missing history."""
from collections import defaultdict
import json
import re

from releases_index import git


def _symbols(folder):
    file = folder / "api-coverage.json"
    if not file.exists():
        return {}
    rows = json.loads(file.read_bytes()).get("symbols", [])
    # Invariants is documented alongside StructuralView but versioned independently.
    return {(row["package"], row["id"], row["signature"]): row["reference"]
            for row in rows if row["package"].split(".")[:2] == ["Immutive", "StructuralView"]}


def _initial_packages(releases, version):
    """Equal reviewed surfaces prove presence in the first stable release of this major."""
    major = version.split(".")[0]
    initial = major + ".0.0"
    if major == "0" or initial not in releases or initial == version:
        return {}
    def surface(v):
        return json.loads(git("show", releases[v] + ":products/StructuralView/website/reference/surface.json"))
    first, current = surface(initial), surface(version)
    return {name: initial for name, digest in current.items()
            if re.fullmatch("[0-9a-f]{64}", digest) and first.get(name) == digest}


def annotate(root, listing, releases=None):
    """Annotate only staged HTML. Never modify release snapshots or coverage evidence."""
    latest = listing["latest"]
    if not latest:
        return
    stable = _symbols(root / "v" / latest)
    if not stable:
        return
    initial = {v: _initial_packages(releases or {}, v) for v in listing["versions"] if v != "next"}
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
            elif key[0] in initial[baseline]:
                since = initial[baseline][key[0]]
                label = (f"Since v{since} in this major", f"この系列では v{since} から")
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
