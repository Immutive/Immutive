"""Read existing evidence without changing it or inferring execution from schema=1."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
import shutil
import sys
from tempfile import TemporaryDirectory

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from eng import release_route, route
from assurance.v1 import report as legacy

KINDS = ("candidate-v1", "measured-source-v1", "measured-report-v1")
require = route.require

# These fields distinguish the current inventory from the two legacy measurements.
# The existing check and package validators remain the authority for their results.
CANDIDATE_FIELDS = frozenset((
    "product", "id", "version", "stage", "commit", "sha256", "bytes", "license", "assets",
    "dependencies", "report", "json", "schema", "publication", "reference_source", "history",
    "reproduction", "checks", "scope", "pending"))


def candidate(data, package, expected):
    diagnostics = "package_diagnostics" in data
    require(set(data) == CANDIDATE_FIELDS | ({"package_diagnostics"} if diagnostics else set()),
            "Expected candidate-v1 fields")
    name, version, commit = expected
    products = route.manifest()
    owners = [key for key, product in products.items() if name in product["packages"]]
    require(len(owners) == 1, "Unknown candidate package")
    owner, = owners
    require((data["id"], data["version"], data["commit"]) == expected
            and data["product"] == owner and data["stage"] == "candidate"
            and data["publication"] is False, "Candidate identity or stage")
    require(not diagnostics or owner == route.IMM, "Unexpected package diagnostics")
    require(all(type(data[key]) is str and data[key].strip() for key in ("scope", "pending")),
            "Expected candidate scope and limitations")
    release_route.check_candidate(data, diagnostics=diagnostics)
    # A one-package read checks that package, not completeness of a release unit.
    # Isolate a copy so the existing directory validator can keep its exact-set rule.
    with TemporaryDirectory() as directory:
        feed = Path(directory)
        filename = f"{name}.{version}.nupkg"
        # Validate the version before using it in a temporary filename.
        require(route.candidate_version(owner, version), "Invalid candidate version")
        shutil.copyfile(package, feed / filename)
        subset = {owner: dict(products[owner], packages=[name])}
        checked = route.candidate(subset, owner, version, feed, commit)
    require(data["sha256"] == checked["sha256"][filename]
            and type(data["bytes"]) is int and data["bytes"] == package.stat().st_size,
            "Candidate package digest or size")
    return dict(package=name, version=version, commit=commit, stage="candidate",
                package_sha256=data["sha256"], package_bytes=data["bytes"],
                checks=[dict(id=key, status=value, evidence=None) for key, value in data["checks"].items()],
                coverage=[], metrics=[], package_diagnostics=data.get("package_diagnostics"),
                environment=None, limitations=[data["scope"], data["pending"]])


def measured(data, package, expected, *, generated):
    if generated:
        # Validate before removing output-only fields: an invalid stage or size must not disappear.
        legacy.shape(data)
        source = {key: value for key, value in data.items() if key not in ("stage", "package_bytes")}
    else:
        source = data
    checked = legacy.validate(source, package, expected)
    require(not generated or checked == data, "Measured report differs from validated input")
    return checked


def read(kind, source, package, expected, source_sha256):
    """Verify one pinned JSON and nupkg, then expose results without an overall pass.

    expected is (package ID, version, full commit). source_sha256 must come from
    the trusted original input, independently of the file being checked now.
    No remote evidence or execution is retrieved. Inputs and existing outputs stay
    unchanged; the package validator uses an automatically removed temporary copy.
    """
    require(kind in KINDS, "Choose an explicit evidence kind")
    require(type(expected) is tuple and len(expected) == 3 and all(type(item) is str for item in expected)
            and re.fullmatch(route.SHA, expected[2]) and expected[2].strip("0"), "Expected package, version and full commit")
    require(type(source_sha256) is str and re.fullmatch(r"[0-9a-f]{64}", source_sha256), "Expected original JSON digest")
    require(source.is_file() and not source.is_symlink() and package.is_file() and not package.is_symlink(),
            "Expected regular JSON and package files")
    raw = source.read_bytes()
    require(sha256(raw).hexdigest() == source_sha256, "Evidence JSON digest")
    data = json.loads(raw, object_pairs_hook=route.unique)
    require(type(data) is dict, "Expected evidence object")
    if kind == "candidate-v1":
        checked = candidate(data, package, expected)
    else:
        checked = measured(data, package, expected, generated=kind == "measured-report-v1")
    return {
        "input": {"kind": kind, "schema": data["schema"], "sha256": source_sha256},
        "package": {key: checked[key] for key in
                    ("package", "version", "commit", "stage", "package_sha256", "package_bytes")},
        "evaluations": [dict(id=row["id"], result=row["status"], evidence=row["evidence"])
                        for row in checked["checks"]],
        "measurements": {"coverage": checked["coverage"], "metrics": checked["metrics"],
                         "package_diagnostics": checked.get("package_diagnostics")},
        "context": {"environment": checked["environment"], "limitations": checked["limitations"]},
        "execution_replayed": False,
        "publication_verified": False,
    }


def text(value, language):
    """Display a read() result; never infer an evaluation from measurements."""
    require(language in ("ja", "en"), "Expected ja or en")
    def label(en, ja):
        return ja if language == "ja" else en

    def safe(item):
        # Keep source text on its own line, without terminal or bidi controls.
        encoded = json.dumps(item, ensure_ascii=False, allow_nan=False)
        return "".join(c if c.isprintable() else f"\\u{ord(c):04x}" for c in encoded)

    kind = value["input"]["kind"]
    package = value["package"]
    heading = label("Candidate inventory", "候補の台帳") if kind == "candidate-v1" else label("Legacy recorded measurements", "旧形式の記録済み実測")
    lines = [f"{heading}: {kind}"]
    for key in ("package", "version", "commit", "stage", "package_sha256"):
        lines.append(f"{key}: {safe(package[key])}")
    lines.extend((f"package_bytes: {package['package_bytes']} B", f"input_sha256: {safe(value['input']['sha256'])}",
                  label("Evaluations (recorded results, no overall pass)", "評価（記録済みの結果。総合合格なし）")))
    states = {"pass": label("recorded pass", "記録上の合格"), "unverified": label("unverified", "未確認"),
              "not-applicable": label("explicitly outside scope", "明示的な対象外")}
    for row in value["evaluations"]:
        lines.append(f"  {safe(row['id'])}: {row['result']} ({states[row['result']]})")
        lines.append("    " + label("Evidence: ", "根拠: ") + (safe(row["evidence"]) if row["evidence"] is not None else label("not recorded", "記録なし")))
    measurements = value["measurements"]
    lines.append(label("Coverage (covered/total, not a new evaluation)", "カバレッジ（実行された件数/総件数。新たな評価ではない）"))
    if not measurements["coverage"]:
        lines.append("  " + label("not measured (no recorded counts)", "未測定（記録された件数なし）"))
    for row in measurements["coverage"]:
        lines.append("  " + safe(row["component"]))
        for key, name in (("lines", label("lines", "行")), ("branches", label("branches", "分岐"))):
            numerator, denominator = row[key]
            lines.append(f"    {name}: {numerator}/{denominator}")
    lines.append(label("Measurements (recorded values and units)", "測定値（記録された値と単位）"))
    if not measurements["metrics"]:
        lines.append("  " + label("not measured", "未測定"))
    for row in measurements["metrics"]:
        lines.append(f"  {safe(row['name'])}: {row['value']} {safe(row['unit'])[1:-1]}")
    lines.append(label("Package diagnostics (separate scope)", "パッケージ診断（独立した評価範囲）"))
    diagnostics = measurements["package_diagnostics"]
    if diagnostics is None:
        lines.append("  " + label("not recorded", "記録なし"))
    else:
        for run in diagnostics["sdks"]:
            lines.append(f"  SDK {safe(run['sdk'])} / {safe(run['tfm'])}  {safe(run['counts'])}")
        lines.append("  " + label("See JSON for individual cases.", "各ケースの詳細は JSON で確認できます。"))
    lines.append(label("Environment: ", "環境: ") + (safe(value["context"]["environment"]) if value["context"]["environment"] is not None else label("not recorded", "記録なし")))
    lines.append(label("Limitations", "制約"))
    lines.extend("  " + safe(item) for item in value["context"]["limitations"])
    lines.append(label("Tests were not rerun. Publication was not verified.", "試験は再実行していません。公開状況は未照合です。"))
    return "\n".join(lines)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("kind", choices=KINDS)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--source-sha256", required=True)
    parser.add_argument("--package", type=Path, required=True)
    parser.add_argument("--id", required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--format", choices=("json", "ja", "en"), default="json")
    args = parser.parse_args()
    value = read(args.kind, args.source, args.package, (args.id, args.version, args.commit), args.source_sha256)
    if args.format == "json":
        print(json.dumps(value, indent=2, ensure_ascii=False, allow_nan=False))
    else:
        # Redirected output on Windows can otherwise use a legacy code page.
        if sys.stdout is sys.__stdout__:
            sys.stdout.reconfigure(encoding="utf-8")
        print(text(value, args.format))


if __name__ == "__main__":
    main()
