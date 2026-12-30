"""Measure the same independent [Pure] consumers against trusted local packages."""
from argparse import ArgumentParser
from collections import Counter
from dataclasses import dataclass
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
from urllib.parse import unquote, urlparse
from xml.etree import ElementTree
from zipfile import ZipFile

CASES = Path(__file__).with_name("cases.txt")
FROZEN = "e89238498bcfc55458c4f3907675937b33eb4bfc05660eba911621f1c9e02ec3"
COUNTS = dict(critical=28, effect=46, pure=46, opaque=5, throws=3)
POSITIVE = {"effect", "critical"}
PROJECT = """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>enable</Nullable>
    <EnableNETAnalyzers>false</EnableNETAnalyzers>
    <NuGetAudit>false</NuGetAudit>
    <UseSharedCompilation>false</UseSharedCompilation>
    <ErrorLog>obj/check.sarif,version=2.1</ErrorLog>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Immutive.Purity" Version="[{version}]" PrivateAssets="all" />
  </ItemGroup>
</Project>
"""
IMPORTS = """using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Immutive.Purity;
"""


def digest(data):
    return sha256(data).hexdigest()


@dataclass(frozen=True)
class Case:
    name: str
    label: str
    reason: str
    source: str
    spans: tuple


def cases():
    raw = CASES.read_bytes()
    if digest(raw) != FROZEN:
        raise ValueError("Input or expectation drift. Check cases.txt against the original.")
    result = {}
    for row in raw.decode().splitlines():
        if not row or row.startswith("#"):
            continue
        name, label, reason, code = row.split(None, 3)
        if name in result or code.count("[Pure]") != 1 or label not in COUNTS:
            raise ValueError(row)
        spans = []
        for opening, closing in ("«»", "‹›"):
            if opening in code:
                if code.count(opening) != 1 or code.count(closing) != 1:
                    raise ValueError(code)
                start = code.index(opening)
                end = code.index(closing)
                spans.append(tuple(len(re.sub("[«»‹›]", "", code[:i])) + 1 for i in (start, end)))
        if (label in POSITIVE) != bool(spans) or (label in POSITIVE) != (reason != "-"):
            raise ValueError(row)
        body = re.sub("[«»‹›]", "", code)
        if not body.isascii():
            raise ValueError("Use ASCII to keep SARIF UTF-16 columns unambiguous")
        source = IMPORTS + "namespace N_" + name.replace("-", "_") + ";\nclass Probe\n{\n" + body + "\n}\n"
        result[name] = Case(name, label, reason, source, tuple(spans))
    if Counter(c.label for c in result.values()) != COUNTS:
        raise ValueError("Incomplete oracle")
    return result


def reason_matches(reason, message):
    # A name in the caller is not enough for a state mutation or an explicit boundary.
    kind, sep, symbol = reason.partition(":")
    if reason == "guid":
        return bool(re.search(r"\b(random identifier|Guid\.(NewGuid|CreateVersion7))\b", message, re.I))
    if sep:
        verb = {"write": r"writ(?:e|es|ing)|mutates?|assigns?",
                "read": r"reads?", "impure": "Impure"}[kind]
        # The standard advice also contains "writes". Require the verb before
        # the expected symbol in the same sentence, e.g. "writes Probe.Count".
        pattern = r"(?i:\b(?:" + verb + r")\b)(?:(?!\.\s).)*\b" + re.escape(symbol) + r"\b"
        return re.search(pattern, message) is not None
    return re.search(r"\b" + re.escape(reason) + r"\b", message) is not None


def classify(case, finding):
    rule = finding["id"] if finding else "none"
    row = {"name": case.name, "expected": case.label, "observed": rule}
    if finding:
        row.update(finding)
        del row["id"]
    if case.label in POSITIVE:
        hit = rule == "PURE001"
        correct_site = hit and finding["line"] == len(case.source.splitlines()) - 1 and (
            finding["line"] == finding["end_line"] and tuple(finding["columns"]) in case.spans)
        correct_reason = hit and reason_matches(case.reason, finding["message"])
        row.update(site=correct_site, reason=correct_reason,
                   passed=correct_reason and correct_site)
    elif case.label == "pure":
        row["passed"] = rule != "PURE001"
    else:
        row["passed"] = rule == {"opaque": "PURE003", "throws": "PURE002"}[case.label]
    return row


def summary(rows):
    known = [r for r in rows if r["expected"] in POSITIVE]
    critical = [r for r in known if r["expected"] == "critical"]
    pure = [r for r in rows if r["expected"] == "pure"]
    strict = sum(r["passed"] for r in known)
    severe_missed = [r["name"] for r in critical if not r["passed"]]
    fp = [r["name"] for r in pure if not r["passed"]]
    controls = [r["name"] for r in rows if r["expected"] in ("opaque", "throws") and not r["passed"]]
    return {
        "known": len(known), "known_id": sum(r["observed"] == "PURE001" for r in known),
        "known_site": sum(r["site"] for r in known), "known_strict": strict,
        "critical": len(critical), "critical_misses": severe_missed,
        "pure": len(pure), "pure_diagnostics": dict(Counter(r["observed"] for r in pure)),
        "false_positives": fp, "other_control_failures": controls,
        "thresholds": {"known_at_least_99pct": 100 * strict >= 99 * len(known),
                       "no_critical_miss": not severe_missed,
                       "pure_below_1pct": 100 * len(fp) < len(pure)}
    }


def build(package, root, inputs):
    with ZipFile(package) as archive:
        spec = ElementTree.fromstring(archive.read("Immutive.Purity.nuspec"))
        if spec.findtext(".//{*}id") != "Immutive.Purity":
            raise ValueError("Unexpected package ID")
        version = spec.findtext(".//{*}version")
        if not re.fullmatch(r"1\.0\.0-rc\.\d+", version):
            raise ValueError(f"Unexpected version {version}")
        analyzer = digest(archive.read("analyzers/dotnet/cs/Immutive.Purity.Analyzers.dll"))
    feed, cache = root / "feed", root / "cache"
    feed.mkdir()
    shutil.copyfile(package, feed / f"Immutive.Purity.{version}.nupkg")
    (root / "Consumer.csproj").write_text(PROJECT.format(version=version))
    (root / ".editorconfig").write_text("root = true\n")
    for name, test in inputs.items():
        (root / (name + ".cs")).write_text(test.source)

    def dotnet(*args):
        run = subprocess.run(["dotnet", *args], cwd=root, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                             text=True, timeout=120, env={**os.environ, "NUGET_PACKAGES": str(cache),
                                                          "DOTNET_PROCESSOR_COUNT": "2",
                                                          "DOTNET_CLI_UI_LANGUAGE": "en-US"})
        if run.returncode:
            raise RuntimeError(run.stdout)
        return run.stdout.strip()

    sdk = dotnet("--version")
    dotnet("restore", "--source", str(feed), "-m:1")
    restored, = cache.rglob("*.nupkg")
    sha = digest(package.read_bytes())
    if digest(restored.read_bytes()) != sha:
        raise ValueError("Restored package differs from input")
    dotnet("build", "--no-restore", "-c", "Release", "-m:1")
    report, = json.loads((root / "obj/check.sarif").read_bytes())["runs"]
    findings = {}
    for item in report["results"]:
        rule = item["ruleId"]
        if rule in {"CS0162", "CS0169", "CS0219", "CS0414", "CS0429", "CS0649", "CS8321"}:
            continue  # Intentional dead code or unused field.
        severity = {"PURE001": "warning", "PURE002": "note", "PURE003": "warning"}.get(rule)
        if not severity or item["level"] != severity or item.get("suppressions"):
            raise ValueError(f"Unexpected diagnostic {item}")
        place = item["locations"][0]["physicalLocation"]
        name = Path(unquote(urlparse(place["artifactLocation"]["uri"]).path)).stem
        if name not in inputs or name in findings:
            raise ValueError(f"Cannot assign a single main finding: {item}")
        span = place["region"]
        findings[name] = dict(id=rule, level=severity, message=item["message"]["text"],
                              line=span["startLine"], end_line=span["endLine"],
                              columns=[span["startColumn"], span["endColumn"]])
    if not findings:
        raise ValueError("No Purity diagnostics, check the analyzer reference")
    rows = [classify(c, findings.get(c.name)) for c in inputs.values()]
    return dict(version=version, sdk=sdk, package_sha256=sha, analyzer_sha256=analyzer,
                summary=summary(rows), rows=rows)


def main():
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path, nargs="+")
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--require-pass", action="store_true", help="Enforce thresholds and controls for last package")
    args = parser.parse_args()
    inputs = cases()
    results = []
    for package in args.package:
        with tempfile.TemporaryDirectory() as temp:
            result = build(package.resolve(), Path(temp), inputs)
        results.append(result)
        print(result["version"], json.dumps(result["summary"], ensure_ascii=False))
    if len({r["sdk"] for r in results}) != 1:
        raise ValueError("Compiler differs across runs")
    payload = dict(cases_sha256=FROZEN, runner_sha256=digest(Path(__file__).read_bytes()),
                   sources_sha256=digest("".join(c.source for c in inputs.values()).encode()), results=results)
    with args.out.open("x", encoding="utf-8") as stream:
        json.dump(payload, stream, ensure_ascii=False, indent=2)
        stream.write("\n")
    last = results[-1]["summary"]
    if args.require_pass and (not all(last["thresholds"].values()) or last["other_control_failures"]):
        raise SystemExit("Thresholds or independent controls failed. Inspect rows in " + str(args.out))


if __name__ == "__main__":
    main()
