"""Reproducible repository and packed-consumer checks using Python's standard library."""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
import posixpath
import re
import shlex
import subprocess
import sys
import tempfile
import time
from urllib.parse import unquote
import xml.etree.ElementTree as ET
import zipfile

from coverage_summary import compare_baseline, configuration as coverage_configuration, display, read_report, select_report, write_summary
from analyzer_consumer import verify_rejected_misuses, write_misuses, write_valid_cases
from ownership_consumer import write_ownership_cases
from floating_point_consumer import write_floating_point_cases
from package_readme import verify_readmes


ROOT = Path(__file__).resolve().parents[1]
PACKAGE_ID = "Immutive.ValueCollections"
REPOSITORY_URL = "https://github.com/Immutive/Immutive"
PROJECT_URL = REPOSITORY_URL + "/tree/main/products/ValueCollections"
SOLUTION = ROOT / "Immutive.ValueCollections.slnx"
RUNTIME_PROJECT = ROOT / "src/Immutive.ValueCollections/Immutive.ValueCollections.csproj"
TEST_PROJECT = ROOT / "tests/Immutive.ValueCollections.Tests/Immutive.ValueCollections.Tests.csproj"
ARTIFACTS = ROOT / "artifacts"
IGNORED_DIRECTORIES = {".git", "bin", "obj", "artifacts", "__pycache__"}
TEXT_EXTENSIONS = {".cs", ".csproj", ".props", ".targets", ".md", ".json", ".yaml", ".yml", ".slnx"}
SEMVER = re.compile(r"(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-[0-9a-z]+(?:[.-][0-9a-z]+)*)?\Z")


def require(condition: bool, message: str) -> None:
    if not condition:
        raise ValueError(message)


def product_only(root=ROOT):
    # A partial or broken monorepo checkout must fail instead of silently dropping tests.
    shared = root.parent.parent
    return not (shared / "eng/products.json").exists() and not (shared / "assurance/v1").exists()


def files():
    for path in sorted(ROOT.rglob("*")):
        if path.is_file() and not any(part in IGNORED_DIRECTORIES for part in path.relative_to(ROOT).parts):
            yield path


def property_value(path: Path, name: str) -> str | None:
    return ET.parse(path).getroot().findtext(f"./PropertyGroup/{name}")


def local_markdown_links(text: str):
    text = re.sub(r"^```.*?^```\s*$", "", text, flags=re.M | re.S)
    for link in re.findall(r"\]\(([^)\s]+)\)", text):
        target = unquote(link.split("#", 1)[0])
        if target and ":" not in target and not target.startswith("/"):
            yield target


def check_repository() -> str:
    props = ROOT / "Directory.Build.props"
    version = property_value(props, "Version")
    require(isinstance(version, str) and SEMVER.fullmatch(version) is not None,
            "Directory.Build.props must contain a canonical lowercase package version.")
    for identifier in version.partition("-")[2].split("."):
        require(not identifier.isdigit() or len(identifier) == 1 or not identifier.startswith("0"),
                "Numeric prerelease identifiers must not have leading zeroes.")
    require(property_value(props, "TreatWarningsAsErrors") == "true", "Warnings must be errors.")
    require(property_value(props, "RepositoryUrl") == REPOSITORY_URL, "RepositoryUrl must identify this repository.")
    for name in ("PackageId", "RootNamespace", "AssemblyName"):
        require(property_value(RUNTIME_PROJECT, name) == PACKAGE_ID, f"Unexpected runtime {name}.")
    require(property_value(RUNTIME_PROJECT, "PackageProjectUrl") == PROJECT_URL,
            "PackageProjectUrl must identify this repository.")

    for path in files():
        if path.suffix in {".csproj", ".props", ".targets"}:
            for node in ET.parse(path).getroot().iter():
                if node.tag in {"NoWarn", "WarningsNotAsErrors", "TreatWarningsAsErrors"}:
                    require(node.tag == "TreatWarningsAsErrors" and node.text == "true",
                            f"Unexpected warning policy override: {path.relative_to(ROOT)}.")
        if path.suffix not in TEXT_EXTENSIONS:
            continue
        text = path.read_text(encoding="utf-8-sig")
        for owner in re.findall(r"https://(?:api\.)?github\.com/(?:repos/)?([^/\s)\"<>]+)/ValueCollections(?:[/\s)\"<>]|$)", text, re.I):
            require(owner.lower() == "immutive", f"Non-canonical repository reference: {path.relative_to(ROOT)}.")
        require("nuget.pkg.github.com/" not in text.lower(),
                f"Repository-specific package feed must not be imported: {path.relative_to(ROOT)}.")
        require(re.search(r"(?<![\w.])ValueCollections\.", text) is None,
                f"Old namespace or package identifier: {path.relative_to(ROOT)}.")

    sample = (ROOT / "examples/QuickStart/Program.cs").read_text(encoding="utf-8").strip()
    fence = "`" * 3
    for name in ("README.md", "README.ja.md"):
        path = ROOT / name
        require(path.is_file(), f"Missing {name}.")
        require(f"{fence}csharp\n{sample}\n{fence}" in path.read_text(encoding="utf-8"),
                f"{name} QuickStart must match examples/QuickStart/Program.cs.")
    for name in ("AGENTS.md", "docs/en/development.md", "docs/ja/development.md"):
        require((ROOT / name).is_file(), f"Missing development entry point: {name}.")

    for path in files():
        if path.suffix != ".md":
            continue
        for target in local_markdown_links(path.read_text(encoding="utf-8")):
            require((path.parent / target).exists(), f"Broken link in {path.relative_to(ROOT)}: {target}.")
    print(f"Repository checks passed: {PACKAGE_ID} {version}", flush=True)
    return version


def run(*args: str, capture: bool = False, allow_failure: bool = False, cwd: Path | None = None):
    print("+ " + shlex.join(str(arg) for arg in args), flush=True)
    return subprocess.run(args, cwd=cwd or ROOT, text=True, check=not capture and not allow_failure,
                          stdout=subprocess.PIPE if capture else None,
                          stderr=subprocess.STDOUT if capture else None)


def restore(target: Path, config: Path | None = None, packages: Path | None = None, cwd: Path | None = None) -> None:
    args = ["dotnet", "restore", str(target), "--disable-parallel", "-m:1", "-nr:false", "-warnaserror"]
    if config:
        args += ["--configfile", str(config)]
    if packages:
        args += ["--packages", str(packages)]
    run(*args, cwd=cwd)


def inspect_package(path: Path, version: str) -> str | None:
    require(path.is_file(), f"Package not found: {path}. Run the full validation command first.")
    required = {
        f"lib/net10.0/{PACKAGE_ID}.dll", f"lib/net10.0/{PACKAGE_ID}.xml",
        f"lib/netstandard2.0/{PACKAGE_ID}.dll", f"lib/netstandard2.0/{PACKAGE_ID}.xml",
        f"analyzers/dotnet/cs/{PACKAGE_ID}.Analyzers.dll", "README.md", "README.ja.md",
        "skills/immutive-valuecollections/SKILL.md", "LICENSE", "NOTICE",
    }
    with zipfile.ZipFile(path) as archive:
        names = set(archive.namelist())
        require(required <= names, f"Missing package assets: {sorted(required - names)}.")
        specs = [name for name in names if name.endswith(".nuspec")]
        require(len(specs) == 1, "Package must contain exactly one nuspec.")
        spec = ET.fromstring(archive.read(specs[0]))
        for element in spec.iter():
            element.tag = element.tag.rsplit("}", 1)[-1]
        require(spec.findtext("./metadata/id") == PACKAGE_ID, "Packed package ID differs from the project.")
        require(spec.findtext("./metadata/version") == version, "Packed package version differs from the project.")
        license_element = spec.find("./metadata/license")
        require(license_element is not None and license_element.get("type") == "expression"
                and license_element.text == "Apache-2.0", "Package must declare the Apache-2.0 license expression.")
        require(archive.read("LICENSE") == (ROOT / "LICENSE").read_bytes(), "Packed license differs from the repository.")
        require(archive.read("NOTICE") == (ROOT / "NOTICE").read_bytes(), "Packed notice differs from the repository.")
        repository = spec.find("./metadata/repository")
        require(repository is not None and repository.get("url") == REPOSITORY_URL,
                "Packed repository metadata is missing or incorrect.")
        commit = repository.get("commit")
        require(spec.findtext("./metadata/projectUrl") == PROJECT_URL, "Packed project URL is incorrect.")
        for name in names:
            require(not name.startswith("/") and ".." not in Path(name).parts, f"Unsafe package path: {name}.")
            if Path(name).suffix in {".md", ".json", ".xml", ".nuspec"}:
                text = archive.read(name).decode("utf-8-sig")
                for owner in re.findall(r"https://(?:api\.)?github\.com/(?:repos/)?([^/\s)\"<>]+)/ValueCollections(?:[/\s)\"<>]|$)", text, re.I):
                    require(owner.lower() == "immutive", f"Non-canonical repository metadata in {name}.")
                require("nuget.pkg.github.com/" not in text.lower(), f"Unexpected repository-specific feed in {name}.")
                if Path(name).suffix == ".md":
                    for target in local_markdown_links(text):
                        resolved = posixpath.normpath(posixpath.join(posixpath.dirname(name), target))
                        require(resolved in names or any(entry.startswith(resolved + "/") for entry in names),
                                f"Broken packaged link in {name}: {target}.")
        for root in (ROOT / "docs", ROOT / "skills"):
            for file in sorted(root.rglob("*")):
                if file.is_file():
                    relative = file.relative_to(ROOT).as_posix()
                    require(relative in names, f"Documentation/skill asset missing from package: {relative}.")
                    require(archive.read(relative) == file.read_bytes(), f"Packed documentation/skill differs from source: {relative}.")
        verify_readmes(archive, spec.findtext("./metadata/readme"), commit)
    print("Packed assets and repository metadata passed.", flush=True)
    return commit


def check_source_link(package_commit: str | None) -> str:
    head = run("git", "rev-parse", "--verify", "HEAD", capture=True)
    if head.returncode != 0:
        print("Source Link: no Git commit is available; commit mapping was not verified.", flush=True)
        return "not verified: no Git commit"
    commit = head.stdout.strip()
    require(package_commit == commit, "Packed repository commit must match the current Git commit.")
    prefix = f"https://raw.githubusercontent.com/Immutive/Immutive/{commit}/"
    for project in (RUNTIME_PROJECT, ROOT / "src/Immutive.ValueCollections.Analyzers/Immutive.ValueCollections.Analyzers.csproj"):
        mappings = list((project.parent / "obj" / "Release").glob(f"*/{project.stem}.sourcelink.json"))
        require(mappings, f"Source Link mapping not found for {project.stem}. Run a Release build from the Git checkout.")
        for mapping in mappings:
            documents = json.loads(mapping.read_text(encoding="utf-8")).get("documents", {})
            require(documents, f"Source Link contains no source mappings: {mapping.relative_to(ROOT)}.")
            require(all(isinstance(url, str) and url.startswith(prefix) for url in documents.values()),
                    f"Source Link must point at this repository and commit: {mapping.relative_to(ROOT)}.")
    print("Source Link repository and commit mappings passed.", flush=True)
    return commit


def check_baseline(package: Path, baseline: Path | None, config: Path | None) -> str:
    if baseline is None:
        print("API baseline: not configured; no released baseline was compared.", flush=True)
        return "not configured"
    require(baseline.is_file(), f"Baseline package not found: {baseline}.")
    require(hashlib.sha256(package.read_bytes()).digest() != hashlib.sha256(baseline.read_bytes()).digest(),
            "The baseline must be an independently selected release, not the package under test.")
    with zipfile.ZipFile(baseline) as archive:
        specs = [name for name in archive.namelist() if name.endswith(".nuspec")]
        require(len(specs) == 1, "Baseline must contain exactly one nuspec.")
        spec = ET.fromstring(archive.read(specs[0]))
        for element in spec.iter():
            element.tag = element.tag.rsplit("}", 1)[-1]
        require(spec.findtext("./metadata/id") == PACKAGE_ID, "Baseline must belong to this package ID.")
        current = property_value(ROOT / "Directory.Build.props", "Version")
        require(spec.findtext("./metadata/version") != current,
                "The baseline must be a different released version, not another build of the current version.")
    args = ["dotnet", "tool", "restore"]
    if config:
        args += ["--configfile", str(config)]
    run(*args)
    run("dotnet", "tool", "run", "apicompat", "package", str(package), "--baseline-package", str(baseline),
        "--enable-rule-cannot-change-parameter-name")
    return str(baseline)


def check_consumer(version: str, package_source: Path | str = ARTIFACTS, *,
                   expected_package: Path | None = None) -> None:
    with tempfile.TemporaryDirectory(prefix="immutive-valuecollections-") as temporary:
        work = Path(temporary)
        project = work / "Consumer.csproj"
        project.write_text(
            f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework>'
            '<OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>'
            '<TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup><ItemGroup>'
            f'<PackageReference Include="{PACKAGE_ID}" Version="[{version}]"/></ItemGroup></Project>', encoding="utf-8")
        config = work / "nuget.config"
        configuration = ET.Element("configuration")
        sources = ET.SubElement(configuration, "packageSources")
        ET.SubElement(sources, "clear")
        ET.SubElement(sources, "add", key="package", value=str(package_source))
        ET.ElementTree(configuration).write(config, encoding="utf-8", xml_declaration=True)
        program = work / "Program.cs"
        packed_contracts = """
Recipes.Verify();
AnalyzerValidCases.ValidInitializers();
System.Collections.Immutable.IImmutableDictionary<int, string> ordered =
    new ValueOrderedDictionary<int, string>([new(2, "two"), new(1, "one")]);
var orderedUpdate = ordered.SetItems([new(2, "updated"), new(3, "three")])
    .AddRange([new(4, "four")]);
if (orderedUpdate is not IValueOrderedDictionary<int, string> orderedValues ||
    !orderedValues.Keys.SequenceEqual([2, 1, 3, 4]) || ordered[2] != "two")
    throw new InvalidOperationException("Packed ordered dictionary contract failed.");
IValueSortedDictionary<int, string> sortedMap = [new(2, "two"), new(1, "one")];
IValueDictionary<int, string> mapContract = sortedMap;
System.Collections.Immutable.IImmutableDictionary<int, string> standardMap = mapContract;
if (standardMap.Add(3, "three") is not IValueSortedDictionary<int, string> updatedSortedMap ||
    !updatedSortedMap.Keys.SequenceEqual([1, 2, 3]) || sortedMap.Count != 2 ||
    !ReferenceEquals(sortedMap.OrderingComparer, updatedSortedMap.OrderingComparer))
    throw new InvalidOperationException("Packed sorted dictionary contract failed.");
IValueSortedSet<int> sortedSet = [3, 1, 2];
IValueSet<int> setContract = sortedSet;
System.Collections.Immutable.IImmutableSet<int> standardSet = setContract;
if (standardSet.Add(4) is not IValueSortedSet<int> updatedSortedSet ||
    !updatedSortedSet.SequenceEqual([1, 2, 3, 4]) || sortedSet.Count != 3 ||
    !ReferenceEquals(sortedSet.OrderingComparer, updatedSortedSet.OrderingComparer))
    throw new InvalidOperationException("Packed sorted set contract failed.");
ValueDeque<int> deque = new ValueDequeBuilder<int>().Build();
ValueMultiMap<int, string> map = new ValueMultiMapBuilder<int, string>().Build();
ValuePriorityQueue<string, int> queue = new ValuePriorityQueueBuilder<string, int>().Build();
if (deque.Count != 0 || map.PairCount != 0 || queue.Count != 0)
    throw new InvalidOperationException("Packed concrete builder return contract failed.");
OwnershipConsumer.Verify(condition =>
{
    if (!condition) throw new InvalidOperationException("Packed ownership transfer contract failed.");
});
FloatingPointConsumer.Verify(condition =>
{
    if (!condition) throw new InvalidOperationException("Packed floating-point comparer contract failed.");
});
"""
        program.write_text((ROOT / "examples/QuickStart/Program.cs").read_text(encoding="utf-8") +
                           "\n" + packed_contracts, encoding="utf-8")
        (work / "Recipes.cs").write_bytes((ROOT / "examples/Recipes/Recipes.cs").read_bytes())
        write_valid_cases(work, version=version)
        write_ownership_cases(work)
        write_floating_point_cases(work)
        restore(project, config, work / "packages")
        if expected_package is not None:
            package_id = PACKAGE_ID.lower()
            restored = work / "packages" / package_id / version / f"{package_id}.{version}.nupkg"
            require(restored.is_file() and hashlib.sha256(restored.read_bytes()).digest() ==
                    hashlib.sha256(expected_package.read_bytes()).digest(),
                    "Restored consumer package differs from the verified public package.")
        build = ["dotnet", "build", str(project), "-c", "Release", "--no-restore", "-m:1", "-nr:false"]
        run(*build, "-warnaserror")
        run("dotnet", "run", "--project", str(project), "-c", "Release", "--no-build", "--no-restore")
        expected_misuses = write_misuses(work, version=version)
        result = run(*build, "-p:TreatWarningsAsErrors=false", capture=True)
        try:
            verify_rejected_misuses(result.stdout, result.returncode, expected_misuses)
        except ValueError:
            print(result.stdout, flush=True)
            raise
        print("Packed analyzer rejected every intentional misuse with its expected diagnostic: " + ", ".join(sorted(expected_misuses)), flush=True)
    print("Isolated package consumer passed.", flush=True)


def prepare_package(version: str, release_package: Path | None) -> None:
    if release_package is None:
        run("dotnet", "pack", str(RUNTIME_PROJECT), "-c", "Release", "--no-build", "--no-restore", "-m:1", "-nr:false",
            "-o", str(ARTIFACTS), "-warnaserror", f"-p:PackageReadmePython={sys.executable}")
        return
    require(release_package.name == f"{PACKAGE_ID}.{version}.nupkg" and release_package.is_file()
            and not release_package.is_symlink(), "Expected the release package for this project version.")
    require(not any(ARTIFACTS.glob("*.nupkg")), "Use a clean package feed for release validation.")
    with (ARTIFACTS / release_package.name).open("xb") as output:
        output.write(release_package.read_bytes())


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--check", action="store_true", help="Run repository and Python harness checks without invoking .NET.")
    mode.add_argument("--package-only", action="store_true", help="Check an already built package and its isolated consumer.")
    mode.add_argument("--release-package", type=Path, help="Run the full checks with this release package instead of packing again.")
    mode.add_argument("--legacy", action="store_true", help="On Windows, validate the packed portable asset with .NET Framework and the minimum compiler host.")
    parser.add_argument("--nuget-config", type=Path, help="Explicit restore configuration for the repository and API compatibility tool.")
    parser.add_argument("--baseline", type=Path, help="Previously released package for an explicit API comparison; never compares a package with itself.")
    parser.add_argument("--coverage-baseline", type=Path, help="Previous measured coverage-summary.json for separate runtime/analyzer line and branch regression gates.")
    args = parser.parse_args()
    if args.legacy:
        if args.nuget_config or args.baseline or args.coverage_baseline:
            parser.error("--legacy uses its isolated package feed and cannot be combined with baseline/configuration options.")
        from validate_legacy import main as legacy_main
        return legacy_main()
    config = args.nuget_config.resolve() if args.nuget_config else None
    baseline = args.baseline.resolve() if args.baseline else None
    coverage_baseline = args.coverage_baseline.resolve() if args.coverage_baseline else None
    report = {"package": PACKAGE_ID, "mode": "check" if args.check else "package" if args.package_only else "full", "steps": []}
    report["coverage"] = {"status": "not measured", "reason": "This mode does not execute tests." if args.check or args.package_only else "The test run has not completed."}
    ARTIFACTS.mkdir(exist_ok=True)
    started = time.monotonic()
    phase = "repository"
    try:
        require(coverage_baseline != ARTIFACTS / "coverage-summary.json", "Use an independently saved coverage baseline, not the current output file.")
        if not args.check and not args.package_only:
            for extension in ("json", "md"):
                (ARTIFACTS / f"coverage-summary.{extension}").unlink(missing_ok=True)
        if config:
            require(config.is_file(), f"Restore configuration does not exist: {config}.")
        current = check_repository()
        from check_publication_evidence import check as check_publication
        check_publication()
        measurement = coverage_configuration(ROOT)
        report["version"] = current
        report["steps"].append("repository")
        previous = None
        if coverage_baseline:
            require(not args.check and not args.package_only, "--coverage-baseline requires full validation.")
            previous = json.loads(coverage_baseline.read_text(encoding="utf-8"))
        phase = "harness"
        if product_only():
            require(args.check, "Full package validation requires the shared assurance/v1 engine.")
            report.update(mode="check-product", shared_assurance="not run: requires assurance/v1")
            print("Product-only check. Tests requiring assurance/v1 are listed as skipped.", flush=True)
        run(sys.executable, "-m", "unittest", "discover", "-s", "eng", "-p", "test_*.py",
            *(["-v"] if product_only() else []))
        report["steps"].append(phase)
        if not args.check:
            if not args.package_only:
                phase = "SDK"
                sdk = run("dotnet", "--version", capture=True)
                sdk.check_returncode()
                measurement["dotnet_sdk"] = sdk.stdout.strip()
                report["dotnet_sdk"] = sdk.stdout.strip()
                head = run("git", "rev-parse", "--verify", "HEAD", capture=True)
                report["commit"] = head.stdout.strip() if head.returncode == 0 else None
                status = run("git", "status", "--porcelain", capture=True)
                report["working_tree_dirty"] = bool(status.stdout.strip()) if status.returncode == 0 else None
                phase = "restore"
                restore(SOLUTION, config)
                report["steps"].append(phase)
                phase = "build"
                run("dotnet", "build", str(SOLUTION), "-c", "Release", "--no-restore", "-m:1", "-nr:false", "-warnaserror")
                report["steps"].append(phase)
                phase = "test"
                results_root = ARTIFACTS / "test-results"
                results_root.mkdir(exist_ok=True)
                results = Path(tempfile.mkdtemp(prefix="run-", dir=results_root))
                test = ["dotnet", "test", str(SOLUTION), "-c", "Release", "--no-build", "--no-restore", "-m:1", "-nr:false",
                        "--logger", "trx;LogFileName=tests.trx", "--results-directory", str(results),
                        "--collect", "XPlat Code Coverage", "--settings", str(ROOT / "eng/coverage.runsettings")]
                test_result = results / "tests.trx"
                report["coverage"] = {"status": "requested", "results_directory": str(results.relative_to(ROOT))}
                test_run = run(*test, allow_failure=True)
                require(test_result.is_file(), "The test run produced no TRX result.")
                counters = ET.parse(test_result).getroot().find(".//{*}Counters")
                require(counters is not None and int(counters.get("executed", "0")) > 0,
                        "The test run executed no tests.")
                report["tests"] = dict(counters.attrib)
                report["test_results"] = str(test_result.relative_to(ROOT))
                test_passed = test_run.returncode == 0 and not any(
                    int(counters.get(key, "0")) for key in ("failed", "error", "timeout", "aborted", "notRunnable"))
                if test_passed:
                    report["steps"].append(phase)
                phase = "coverage"
                try:
                    coverage_files = sorted(results.rglob("coverage.cobertura.xml"))
                    selected, report_hash = select_report(coverage_files)
                    coverage = read_report(selected, ROOT, measurement)
                    coverage["status"] = "measured" if test_passed else "diagnostic_failed_test_run"
                    coverage["test_run"] = {"status": "passed" if test_passed else "failed", "exit_code": test_run.returncode,
                                            "counters": report["tests"]}
                    coverage["commit"] = report["commit"]
                    coverage["working_tree_dirty"] = report["working_tree_dirty"]
                    coverage["reports"] = [str(path.relative_to(ROOT)) for path in coverage_files]
                    coverage["report_sha256"] = report_hash
                    regressions = compare_baseline(coverage, previous) if previous is not None and test_passed else []
                    gate_status = "failed" if regressions else "passed" if previous is not None else "not configured (measurement only)"
                    coverage["regression_gate"] = {
                        "status": gate_status if test_passed else "not evaluated (tests failed)",
                        "baseline": str(coverage_baseline) if coverage_baseline else None, "regressions": regressions,
                    }
                    write_summary(coverage, ARTIFACTS)
                    report["coverage"] = {
                        "status": coverage["status"], "summary": "artifacts/coverage-summary.json", "details": "artifacts/coverage-summary.md",
                        "components": {name: {kind: component[kind] for kind in ("handwritten", "generated")}
                                       for name, component in coverage["components"].items()},
                        "regression_gate": coverage["regression_gate"],
                    }
                except (ValueError, OSError, ET.ParseError) as error:
                    report["coverage"] = {"status": "not measured", "error": str(error)}
                    if not test_passed:
                        print(f"Coverage diagnostics unavailable after test failure: {error}", file=sys.stderr, flush=True)
                        phase = "test"
                        test_run.check_returncode()
                        require(False, "TRX contains test failures; coverage diagnostics are also unavailable.")
                    raise
                for name, component in coverage["components"].items():
                    values = component["handwritten"]
                    print(f"Coverage {name}: lines {display(values['lines'])}; branches {display(values['branches'])}.", flush=True)
                print("Uncovered locations and measurement conditions: artifacts/coverage-summary.md and .json.", flush=True)
                if not test_passed:
                    phase = "test"
                    print("Coverage is diagnostic only because the test run failed; it cannot be a baseline.", file=sys.stderr, flush=True)
                    test_run.check_returncode()
                    require(False, "TRX contains test failures despite a zero test process exit code.")
                require(not regressions, "Coverage regressed: " + "; ".join(regressions))
                report["steps"].append(phase)
                phase = "release package" if args.release_package else "pack"
                prepare_package(current, args.release_package)
                report["steps"].append(phase)
            phase = "package assets"
            package = ARTIFACTS / f"{PACKAGE_ID}.{current}.nupkg"
            package_commit = inspect_package(package, current)
            report["steps"].append(phase)
            if baseline:
                print(f"Package size: {package.stat().st_size} bytes; released baseline: {baseline.stat().st_size} bytes.", flush=True)
            phase = "Source Link"
            report["source_link"] = check_source_link(package_commit)
            if not report["source_link"].startswith("not verified"):
                # objの生成物だけでなく、配布されるDLL自身のPDB・Source Linkを確認する。
                checker = ROOT / "eng/check_debug_symbols.cs"
                run("dotnet", "run", "--file", str(checker), "--", str(package), report["source_link"], "--monorepo")
                wrong_commit = "0" * len(report["source_link"])
                negative = run("dotnet", "run", "--file", str(checker), "--", str(package), wrong_commit,
                               "--monorepo", capture=True)
                require(negative.returncode != 0 and "Source Link does not point to the verified commit" in negative.stdout,
                        "Embedded PDB checker must reject an incorrect Source Link commit.")
                report["steps"].append(phase)
            phase = "API baseline"
            report["api_baseline"] = check_baseline(package, baseline, config)
            if baseline:
                report["steps"].append(phase)
            phase = "package consumer"
            check_consumer(current, expected_package=args.release_package)
            report["steps"].append(phase)
            report["package_sha256"] = hashlib.sha256(package.read_bytes()).hexdigest()
        report["status"] = "passed"
        print(f"Verification passed ({report['mode']}).", flush=True)
        return 0
    except (ValueError, OSError, ET.ParseError, zipfile.BadZipFile, subprocess.CalledProcessError) as error:
        report.update(status="failed", failed_step=phase, error=str(error))
        print(f"FAILED [{phase}]: {error}", file=sys.stderr, flush=True)
        print("Fix the reported step and rerun the same command. Detailed step results are in artifacts/verification.json.", file=sys.stderr)
        return 1
    finally:
        report["elapsed_seconds"] = round(time.monotonic() - started, 3)
        (ARTIFACTS / "verification.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    raise SystemExit(main())
