"""Summarize one Coverlet Cobertura report without hiding product coverage gaps."""

from __future__ import annotations

import hashlib
import json
from pathlib import Path
import posixpath
import re
import xml.etree.ElementTree as ET


COMPONENTS = {
    "runtime": "Immutive.ValueCollections",
    "analyzer": "Immutive.ValueCollections.Analyzers",
}
SETTINGS = {
    "Format": "cobertura",
    "Include": ",".join(f"[{assembly}]*" for assembly in COMPONENTS.values()),
    "IncludeTestAssembly": "false",
    "SkipAutoProps": "false",
    "UseSourceLink": "false",
    "ExcludeAssembliesWithoutSources": "None",
}


def require(condition: bool, message: str) -> None:
    if not condition:
        raise ValueError(message)


def configuration(root: Path) -> dict:
    project = ET.parse(root / "tests/Immutive.ValueCollections.Tests/Immutive.ValueCollections.Tests.csproj").getroot()
    packages = {node.get("Include"): node.get("Version", "") for node in project.iter("PackageReference")}
    for package in ("coverlet.collector", "Microsoft.NET.Test.Sdk"):
        require(re.fullmatch(r"\d+\.\d+\.\d+", packages.get(package, "")) is not None,
                f"Pin a stable {package} version in the test project.")
    require(tuple(map(int, packages["Microsoft.NET.Test.Sdk"].split("."))) >= (18, 4, 0),
            "This collector requires Microsoft.NET.Test.Sdk 18.4.0 or later.")
    require(project.findtext("./PropertyGroup/TestingPlatformDotnetTestSupport") == "false",
            "Coverlet collector requires VSTest; TestingPlatformDotnetTestSupport must be false.")
    settings = ET.parse(root / "eng/coverage.runsettings").getroot()
    collectors = settings.findall("./DataCollectionRunSettings/DataCollectors/DataCollector")
    require(len(collectors) == 1 and collectors[0].get("friendlyName") == "XPlat Code Coverage",
            "Configure exactly one XPlat Code Coverage collector.")
    nodes = collectors[0].findall("./Configuration/*")
    require(len(nodes) == len(SETTINGS) and {node.tag: node.text for node in nodes} == SETTINGS,
            "Coverage settings must include both product assemblies without file, type, attribute, or property exclusions.")
    for assembly in COMPONENTS.values():
        for path in (root / "src" / assembly).rglob("*.cs"):
            if not {"bin", "obj"}.intersection(path.relative_to(root).parts):
                require(re.search(r"\bExcludeFrom(?:Code)?Coverage(?:Attribute)?\b", path.read_text(encoding="utf-8-sig")) is None,
                        f"Product coverage exclusion requires review: {path.relative_to(root)}.")
    return {
        "collector": "coverlet.collector",
        "collector_version": packages["coverlet.collector"],
        "test_sdk_version": packages["Microsoft.NET.Test.Sdk"],
        "target_framework": project.findtext("./PropertyGroup/TargetFramework"),
        "build_configuration": "Release",
        "settings": SETTINGS,
    }


def metric(covered: int, total: int) -> dict:
    require(0 <= covered <= total, f"Invalid coverage count: {covered}/{total}.")
    return {"covered": covered, "total": total, "uncovered": total - covered,
            "percent": round(100 * covered / total, 6) if total else None}


def totals(files: list[dict]) -> dict:
    return {kind: metric(sum(file[kind]["covered"] for file in files),
                         sum(file[kind]["total"] for file in files)) for kind in ("lines", "branches")}


def source_path(filename: str, sources: list[str], assembly: str) -> str:
    """Resolve normal, Windows, and deterministic PDB paths to a repository path."""
    candidates = [filename, *(posixpath.join(source.replace("\\", "/"), filename.replace("\\", "/")) for source in sources)]
    marker = f"src/{assembly}/"
    matches = set()
    for candidate in candidates:
        normalized = posixpath.normpath(candidate.replace("\\", "/"))
        start = normalized.find(marker)
        if start >= 0 and (start == 0 or normalized[start - 1] == "/"):
            matches.add(normalized[start:])
    require(len(matches) == 1, f"Coverage source does not resolve uniquely under {marker}: {filename!r}.")
    return matches.pop()


def select_report(paths: list[Path]) -> tuple[Path, str]:
    """Accept VSTest's byte-identical attachment copies, never merge different runs."""
    require(bool(paths), "The requested coverage collector produced no fresh Cobertura report.")
    ordered = sorted(paths)
    content = ordered[0].read_bytes()
    for path in ordered[1:]:
        require(path.read_bytes() == content,
                f"Conflicting Cobertura reports: {ordered[0]} and {path}. Only byte-identical attachment copies may be deduplicated.")
    return ordered[0], hashlib.sha256(content).hexdigest()


def read_report(path: Path, root: Path, measurement: dict) -> dict:
    document = ET.parse(path).getroot()
    require(document.tag == "coverage", "Expected a Cobertura coverage report.")
    sources = [node.text or "" for node in document.findall("./sources/source")]
    packages = document.findall("./packages/package")
    require(len(packages) == len(COMPONENTS) and {node.get("name") for node in packages} == set(COMPONENTS.values()),
            "Coverage must contain both product assemblies and no test or dependency assemblies.")
    components = {}
    all_files = []
    for component, assembly in COMPONENTS.items():
        package = next(node for node in packages if node.get("name") == assembly)
        files = {}
        for cls in package.findall("./classes/class"):
            relative = source_path(cls.get("filename", ""), sources, assembly)
            generated = "obj" in Path(relative).parts
            require(generated or (root / relative).is_file(), f"Coverage source is missing: {relative}.")
            file = files.setdefault(relative, {
                "path": relative, "kind": "generated" if generated else "handwritten",
                "line_hits": [], "branch_counts": [], "uncovered_lines": [], "incomplete_branches": [],
            })
            # Coverlet repeats method lines in class/lines. Count the method entries once,
            # preserving distinct methods on the same source line, as Coverlet does.
            for method in cls.findall("./methods/method"):
                name = method.get("name", "") + method.get("signature", "")
                for line in method.findall("./lines/line"):
                    number, hits = int(line.get("number", "0")), int(line.get("hits", "-1"))
                    require(number > 0 and hits >= 0, f"Invalid line coverage in {relative}.")
                    location = {"line": number, "class": cls.get("name"), "method": name}
                    file["line_hits"].append(hits > 0)
                    if hits == 0:
                        file["uncovered_lines"].append(location)
                    if line.get("branch", "false").lower() == "true":
                        match = re.fullmatch(r"[\d.]+% \((\d+)/(\d+)\)", line.get("condition-coverage", ""))
                        require(match is not None, f"Missing branch counts at {relative}:{number}.")
                        covered, total = map(int, match.groups())
                        require(0 <= covered <= total and total > 0, f"Invalid branch counts at {relative}:{number}.")
                        file["branch_counts"].append((covered, total))
                        if covered < total:
                            file["incomplete_branches"].append({**location, "covered": covered, "total": total})
        for file in files.values():
            hits = file.pop("line_hits")
            branches = file.pop("branch_counts")
            file["lines"] = metric(sum(hits), len(hits))
            file["branches"] = metric(sum(covered for covered, _ in branches), sum(total for _, total in branches))
            for key in ("uncovered_lines", "incomplete_branches"):
                file[key].sort(key=lambda point: (point["line"], point["class"], point["method"]))
        ordered = [files[name] for name in sorted(files)]
        handwritten = totals([file for file in ordered if file["kind"] == "handwritten"])
        require(handwritten["lines"]["total"] > 0 and handwritten["lines"]["covered"] > 0,
                f"No handwritten {component} code was measured and executed; check collector instrumentation.")
        inventory = {file.relative_to(root).as_posix() for file in (root / "src" / assembly).rglob("*.cs")
                     if not {"bin", "obj"}.intersection(file.relative_to(root).parts)}
        measured_files = {file["path"] for file in ordered if file["lines"]["total"] > 0}
        components[component] = {
            "assembly": assembly, "handwritten": handwritten,
            "generated": totals([file for file in ordered if file["kind"] == "generated"]),
            "source_files_without_sequence_points": sorted(inventory - measured_files), "files": ordered,
        }
        all_files += ordered
    combined = totals(all_files)
    for kind in ("lines", "branches"):
        require(combined[kind]["covered"] == int(document.get(f"{kind}-covered", "-1")) and
                combined[kind]["total"] == int(document.get(f"{kind}-valid", "-1")),
                f"Detailed {kind} coverage does not match the Cobertura totals; do not publish a partial summary.")
    return {
        "schema_version": 1, "status": "measured", "measurement": measurement,
        "scope": "Handwritten runtime and analyzer code; generated obj sources are reported separately.",
        "exclusions": [],
        "instrumenter_limits": "Coverlet omits compiler-generated non-source instructions and unreachable branches; no manual product exclusions are configured.",
        "components": components,
    }


def compare_baseline(summary: dict, baseline: dict) -> list[str]:
    require(isinstance(baseline, dict) and baseline.get("schema_version") == summary["schema_version"] and baseline.get("status") == "measured",
            "The coverage baseline must be a measured coverage-summary.json from this harness.")
    require(isinstance(baseline.get("test_run"), dict) and baseline["test_run"].get("status") == "passed",
            "The coverage baseline must come from a passing test run; diagnostic measurements are not baselines.")
    require(baseline.get("measurement") == summary["measurement"],
            "The coverage baseline used different tools or measurement settings; review and measure a new baseline.")
    require(isinstance(baseline.get("components"), dict), "The coverage baseline has no component measurements.")
    regressions = []
    for component in COMPONENTS:
        previous_scope = baseline["components"].get(component)
        require(isinstance(previous_scope, dict) and isinstance(previous_scope.get("handwritten"), dict),
                f"The coverage baseline has no handwritten {component} measurements.")
        previous_component = previous_scope["handwritten"]
        for kind in ("lines", "branches"):
            current = summary["components"][component]["handwritten"][kind]
            previous = previous_component.get(kind, {})
            require(isinstance(previous, dict), f"The coverage baseline has invalid {component} {kind} counts.")
            covered, total = previous.get("covered"), previous.get("total")
            require(type(covered) is int and type(total) is int and 0 <= covered <= total,
                    f"The coverage baseline has invalid {component} {kind} counts.")
            if total and (not current["total"] or current["covered"] * total < covered * current["total"]):
                regressions.append(f"{component} {kind}: {current['covered']}/{current['total']} < {covered}/{total}")
    return regressions


def line_ranges(numbers: list[int]) -> str:
    ranges = []
    for number in sorted(set(numbers)):
        if ranges and number == ranges[-1][1] + 1:
            ranges[-1][1] = number
        else:
            ranges.append([number, number])
    return ", ".join(str(start) if start == end else f"{start}-{end}" for start, end in ranges) or "none"


def display(value: dict) -> str:
    if value["total"] == 0:
        return "n/a (0/0)"
    # Truncate the display so an incomplete result never rounds up to 100%.
    percent = (10000 * value["covered"] // value["total"]) / 100
    return f"{percent:.2f}% ({value['covered']}/{value['total']})"


def write_summary(summary: dict, destination: Path) -> None:
    destination.mkdir(parents=True, exist_ok=True)
    (destination / "coverage-summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    lines = ["## Product coverage", ""]
    if summary["status"] == "diagnostic_failed_test_run":
        lines += ["**Diagnostic only: the associated test run failed. These measurements cannot serve as a baseline.**", ""]
    lines += ["| Component | Lines | Branches |", "| --- | --- | --- |"]
    for name, component in summary["components"].items():
        for scope in ("handwritten", "generated"):
            values = component[scope]
            lines.append(f"| {name} ({scope}) | {display(values['lines'])} | {display(values['branches'])} |")
    lines += ["", "Goal: 100% of measured handwritten lines and branches. Zero denominators are not 100%.",
              "No manual product exclusions. Generated obj sources are shown separately.",
              summary["instrumenter_limits"], "", f"Regression gate: {summary['regression_gate']['status']}."]
    if summary["regression_gate"].get("regressions"):
        lines += ["", *(f"- {regression}" for regression in summary["regression_gate"]["regressions"])]
    lines += ["", "### Uncovered areas", "", "Counts follow Coverlet method/line entries, including multiple methods on one source line.",
              "Branch locations below identify incomplete source lines; Cobertura does not identify the missing branch outcome.", "",
              "| Source | Lines | Branches | Uncovered lines | Incomplete branches (covered/total) |",
              "| --- | --- | --- | --- | --- |"]
    for component in summary["components"].values():
        for file in component["files"]:
            if file["lines"]["uncovered"] or file["branches"]["uncovered"]:
                branches = ", ".join(f"{point['line']} ({point['covered']}/{point['total']})" for point in file["incomplete_branches"]) or "none"
                uncovered = line_ranges([point["line"] for point in file["uncovered_lines"]])
                lines.append(f"| `{file['path']}` | {display(file['lines'])} | {display(file['branches'])} | {uncovered} | {branches} |")
    for component in summary["components"].values():
        if component["source_files_without_sequence_points"]:
            lines += ["", f"{component['assembly']} source files with no reported sequence points (review declaration-only files separately):", ""]
            lines += [f"- `{path}`" for path in component["source_files_without_sequence_points"]]
    lines += ["", "The JSON summary retains class and method locations. Coverage measures execution, not contract correctness."]
    (destination / "coverage-summary.md").write_text("\n".join(lines) + "\n", encoding="utf-8")
