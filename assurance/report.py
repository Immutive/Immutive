"""Build and recheck the candidate inventory for a local feed. No promotion or publication."""
import argparse
from html import escape
import json
from pathlib import Path
import re
import shutil
import sys
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
sys.path.insert(0, str(ROOT))
from design import brand
from eng import route

require = route.require


def read(name):
    return json.loads((HERE / name).read_bytes(), object_pairs_hook=route.unique)


def packed(products, feed, commit):
    """Re-use the product-specific tag, package and dependency checks on isolated subsets."""
    require(feed.is_dir() and not feed.is_symlink(), "Expected a local candidate directory")
    pending = {p.name for p in feed.iterdir()}
    rows = []
    for group, product in products.items():
        xml = ET.parse(ROOT / product["root"] / "Directory.Build.props")
        field = "InvariantsVersion" if group == "invariants" else "Version"
        version = xml.findtext("PropertyGroup/" + field)
        require(route.candidate_version(group, version), f"Invalid version for {group}")
        with TemporaryDirectory() as directory:
            target = Path(directory)
            files = {}
            for package in product["packages"]:
                path = feed / f"{package}.{version}.nupkg"
                require(path.is_file() and not path.is_symlink(), f"Missing {path.name}")
                pending.remove(path.name)
                files[package] = Path(shutil.copyfile(path, target / path.name))
            hashes = route.candidate(products, group, version, target, commit)["sha256"]
            for package, path in files.items():
                with ZipFile(path) as z:
                    spec = ET.fromstring(z.read(package + ".nuspec"))
                    metadata, = spec.findall("{*}metadata")
                    license_node, = metadata.findall("{*}license")
                    require(license_node.get("type") == "expression" and license_node.text, package)
                    dlls = sorted(n for n in z.namelist() if n.endswith(".dll"))
                    require(all(z.read(n).startswith(b"MZ") for n in dlls), package)
                    require(z.testzip() is None, "Corrupted archive")
                    deps = sorted({(d.get("id"), d.get("version")) for d in
                                   metadata.findall(".//{*}dependency")})
                rows.append(dict(product=group, id=package, version=version, stage="candidate",
                                 commit=commit, sha256=hashes[path.name], bytes=path.stat().st_size,
                                 license=license_node.text, assets=dlls, dependencies=deps))
    require(not pending, f"Unexpected feed entries {sorted(pending)}")
    return rows


def encode(data):
    return (json.dumps(data, indent=2, ensure_ascii=False) + "\n").encode()


def html(title, content, styles):
    # Candidate reports can be opened from a standalone archive or a portal snapshot.
    # Embed the same rules at build time so an old report never picks up a later theme.
    heading = re.sub(r"\.(?=[A-Z])", ".<wbr>", escape(title))
    return f"""<!doctype html><html lang="ja"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex">
<title>{escape(title)} · Immutive</title><style>{styles}</style></head>
<body><header><div class="wrap bar">{brand.logo("https://immutive.github.io/Immutive/ja/")}</div></header>
<main class="wrap prose report">
<div class="report-heading"><span class="badge">開発候補 / Candidate</span> 公開判定なし / No release approval</div>
<h1>{heading}</h1>
{content}</main></body></html>
""".encode()


CHECKS = {
    "package_identity": "ID・版・ソース / Package identity and source",
    "assemblies_present": "同梱 DLL / Assemblies",
    "dependency_scope": "製品依存 / Dependencies",
    "contracts": "契約 / Contracts",
    "coverage": "カバレッジ / Coverage",
    "performance": "性能 / Performance",
    "compatibility": "互換性 / Compatibility",
    "adoption_cost": "導入負担 / Adoption cost",
    "published_signature": "公開後の署名 / Post-release signature",
}
STATES = {
    "pass": "確認済み / Checked",
    "unverified": "未確認 / Unverified",
    "not-applicable": "対象外 / Not applicable",
}


def results(checks):
    require(set(checks) == set(CHECKS) and set(checks.values()) <= STATES.keys(), "Unknown check or state")
    rows = []
    for state, label in STATES.items():
        items = [name for key, name in CHECKS.items() if checks[key] == state]
        if items:
            rows.append(f'<tr><th scope="row" class="{state}">{label}</th><td>{" · ".join(items)}</td></tr>')
    return ('<table><thead><tr><th scope="col">結果 / Status</th><th scope="col">項目 / Scope</th>'
            '</tr></thead><tbody>' + "".join(rows) + '</tbody></table>')


def reference(r):
    label = ("公開時記録 / Published record" if r["stage"] == "published-record"
             else "過去の開発候補 / Earlier candidate")
    return (f'<article>{label} · <a href="{escape(r["source"])}">{escape(r["id"])} '
            f'{escape(r["version"])}</a><br>{escape(r["summary"])}<br>'
            f'Commit <code>{r["commit"]}</code><br>SHA-256 <code>{r["sha256"]}</code></article>')


def candidate_checks():
    """The inventory verifies package contents, not test execution or publication."""
    return {"package_identity": "pass", "assemblies_present": "pass",
            "dependency_scope": "pass", "contracts": "unverified",
            "coverage": "unverified", "performance": "unverified",
            "compatibility": "unverified", "adoption_cost": "unverified",
            "published_signature": "not-applicable"}


def render(feed, commit):
    products = route.manifest()
    profiles = read("profiles.json")
    ids = {p for spec in products.values() for p in spec["packages"]}
    require(set(profiles) == ids, "Quality profile coverage mismatch")
    history = read("history.json")
    require(len({(row["id"], row["stage"], row["commit"]) for row in history}) == len(history),
            "Duplicate comparison record")
    require({("Immutive.ValueCollections", "published-record"),
             ("Immutive.Invariants", "candidate-record"),
             ("Immutive.Immutability", "candidate-record")} <= {(r["id"], r["stage"]) for r in history},
            "Missing previously captured evidence")
    for old in history:
        require(old["id"] in ids and old["stage"] in ("published-record", "candidate-record")
                and re.fullmatch(route.SHA, old["commit"]) and re.fullmatch("[a-f0-9]{64}", old["sha256"])
                and old["source"].startswith("https://github.com/Immutive/"), "Invalid comparison record")
    index = dict(schema=1, commit=commit, packages=[], history=history, publication=False)
    files = {}
    styles = brand.stylesheet() + brand.css("reports.css")
    nav = ['<p>同じ版番号の過去記録は別欄を参照。Earlier builds are listed separately. '
           '<a href="index.json">JSON</a></p>',
           '<div class="table-scroll" role="region" tabindex="0" aria-label="パッケージ / Packages">'
           '<table class="packages"><thead><tr><th scope="col">パッケージ / Package</th>'
           '<th scope="col">版 / Version</th><th scope="col">対象 / Scope</th>'
           '<th scope="col">容量 / Bytes</th></tr></thead><tbody>']
    for row in packed(products, feed, commit):
        package, version = row["id"], row["version"]
        tests, scope, limits = profiles[package]
        require(all(v.strip() for v in (tests, scope, limits)), f"Incomplete profile {package}")
        require((ROOT / "products" / tests).is_dir(), f"Missing reference {tests}")
        path = f"{package}/{version}/candidate/{commit}/"
        evidence = [ref for ref in history if ref["id"] == package]
        summary = dict(row, report=path + "index.html", json=path + "report.json")
        index["packages"].append(summary)
        source = f"{route.REPOSITORY}/tree/{commit}/products/{tests}"
        method = f"{route.REPOSITORY}/blob/{commit}/assurance/README.md"
        report = dict(summary, schema=1, publication=False, reference_source=source, history=evidence,
                      reproduction=method,
                      checks=candidate_checks(),
                      scope=scope, pending=limits)
        files[path + "report.json"] = encode(report)
        data = (f'<p><a href="../../../../index.html">一覧 / Index</a> · <a href="report.json">JSON</a>'
                f' · <a href="{method.removesuffix(".md")}.ja.md">再現手順</a> · <a href="{method}">Reproduce</a></p>'
                '<h2>パッケージの照合 / Package checks</h2>'
                + results(report["checks"])
                + '<div class="notice warning" role="note"><strong>未確認 / Unverified</strong> · '
                f'<a href="{escape(source)}">{escape(scope)}</a> · {escape(limits)}</div>'
                + '<h2>対象 / Identity</h2>'
                f'<p>Commit <code>{commit}</code><br>SHA-256 <code>{row["sha256"]}</code><br>'
                f'{row["bytes"]:,} B · {escape(row["license"])}</p>'
                '<h3>同梱 DLL / Assemblies</h3>'
                + "".join(f'<div><code>{escape(n)}</code></div>' for n in row["assets"])
                + '<h3>依存 / Dependencies</h3>'
                + ("".join(f'<div><code>{escape(n)} {escape(v)}</code></div>'
                           for n, v in row["dependencies"]) or "なし / None")
                + '<h2>過去の別ビルド / Other builds</h2>'
                + ("".join(reference(item) for item in evidence) or "記録なし / No linked record"))
        files[path + "index.html"] = html(package + " " + version, data, styles)
        nav.append(f'<tr><th scope="row"><a href="{summary["report"]}">{package}</a></th>'
                   f'<td>{version}</td><td>{escape(scope)}</td><td>{row["bytes"]:,}</td></tr>')
    nav.append("</tbody></table></div><h2>過去の別ビルド / Other builds</h2>")
    nav.extend(reference(ref) for ref in history)
    files["index.html"] = html("品質評価報告書 / Quality reports", "".join(nav), styles)
    files["index.json"] = encode(index)
    return files


def execute(action, feed, out, commit):
    require(not out.is_symlink() and not out.resolve().is_relative_to(feed.resolve()), "Invalid output path")
    files = render(feed, commit)
    if action == "build":
        require(not out.exists() or not any(out.iterdir()), "Use a new or empty output directory")
        for name, value in files.items():
            output = out / name
            output.parent.mkdir(parents=True, exist_ok=True)
            output.write_bytes(value)
    require(action in ("build", "verify") and out.is_dir(), "Missing report directory")
    actual = set()
    for path in out.rglob("*"):
        require(not path.is_symlink(), "Link in output")
        if not path.is_dir():
            name = path.relative_to(out).as_posix()
            require(path.is_file() and name in files and files[name] == path.read_bytes(), name)
            actual.add(name)
    require(actual == set(files), "Missing report")
    print(f"PASS {action}: {len(json.loads(files['index.json'])['packages'])} candidates, "
          f"{len(files)} HTML/JSON files, publication disabled")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("build", "verify"))
    parser.add_argument("--feed", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--commit", required=True)
    args = parser.parse_args()
    execute(args.action, args.feed, args.out, args.commit)
