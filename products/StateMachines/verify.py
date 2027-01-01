"""Check the exact package and the two READMEs from clean, local-only restores."""
import argparse
import base64
import csv
import os
from pathlib import Path
import posixpath
import re
import shutil
from statistics import median
import subprocess
import sys
from time import perf_counter
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parent
NAME = "Immutive.StateMachines"
VERSION = ET.parse(ROOT / "Directory.Build.props").findtext("PropertyGroup/StateMachinesVersion")
FILE = f"{NAME}.{VERSION}.nupkg"
DLL = f"{NAME}.dll"
UPGRADES = ("0.1.0-beta.1", "0.1.0-rc.3", "0.1.0-rc.4")
DOCS = ("README.md", "README.ja.md")
GUIDES = (*DOCS, "API.md", "API.ja.md", "PERFORMANCE.md", "PERFORMANCE.ja.md")
os.environ.update(DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_UI_LANGUAGE="en")
os.environ.pop("NUGET_PACKAGES", None)


def check(condition, message):
    if not condition:
        raise ValueError(message)


def run(folder, *args, **options):
    return subprocess.check_output(args, cwd=folder, text=True, timeout=180, **options).strip()


def build(folder, project, binary, *properties):
    start = perf_counter()
    subprocess.run(["dotnet", "build", "-c", "Release", "-v", "quiet", *properties],
                   cwd=folder, check=True, timeout=180)
    print(f"Build {project} incl. restore {(perf_counter()-start)*1000:.0f} ms", flush=True)
    output = folder / "bin/Release/net10.0"
    check((output / DLL).read_bytes() == binary, f"{folder} loaded a different DLL")
    return output / (project + ".dll")


def check_guide_links(archive):
    # ZIP paths use / on both platforms. Check GitHub source references against
    # this checkout so a new PR can verify its links before it reaches main.
    entries = set(archive.namelist())
    source = "https://github.com/Immutive/Immutive/"
    for guide in sorted(name for name in entries if name.endswith(".md")):
        for link in re.findall(r"\]\(([^)]+)\)", archive.read(guide).decode("utf-8")):
            path, _, anchor = link.partition("#")
            error = f"{guide} links to a missing destination: {link}"
            if path.startswith("https://"):
                for kind in ("blob", "tree"):
                    prefix = f"{source}{kind}/main/products/StateMachines"
                    if path == prefix or path.startswith(prefix + "/"):
                        target = ROOT / path.removeprefix(prefix).lstrip("/")
                        check(target.is_file() if kind == "blob" else target.is_dir(), error)
                continue
            target = posixpath.normpath(posixpath.join(posixpath.dirname(guide), path)) if path else guide
            check(target in entries, error)
            if anchor:
                headings = re.findall(r"^#+ (.+)$", archive.read(target).decode("utf-8"), re.M)
                check(anchor in {text.strip().lower().replace(" ", "-") for text in headings}, error)


def inspect_package(package):
    with ZipFile(package) as archive:
        metadata = ET.fromstring(archive.read(NAME + ".nuspec")).find("{*}metadata")
        check(metadata.findtext("{*}id") == NAME and metadata.findtext("{*}version") == VERSION,
              "Package name or version changed")
        check(not metadata.findall(".//{*}dependency"), "Unexpected package dependencies")
        for resource in (*GUIDES, "LICENSE", "Directory.Build.props", "skills/immutive-statemachines/SKILL.md"):
            check(archive.read(resource) == (ROOT / resource).read_bytes(), f"Outdated {resource}")
        samples = {file.relative_to(ROOT).as_posix(): file for file in (ROOT / "samples").glob("*/*")
                   if file.is_file() and file.suffix in {".cs", ".csproj", ".md"}}
        check({f for f in archive.namelist() if f.startswith("samples/")} == set(samples),
              "Unexpected packaged sample files")
        for name, file in samples.items():
            check(archive.read(name) == file.read_bytes(), f"Outdated sample {name}")
        check_guide_links(archive)
        check(archive.read(f"lib/net10.0/{NAME}.xml"), "Missing API documentation")
        return archive.read("lib/net10.0/" + DLL)


def check_readmes(path, package, binary):
    # Outside the source tree, with no shared build properties or cached packages.
    path.mkdir()
    shutil.copyfile(ROOT / "NuGet.Config", path / "NuGet.Config")
    (path / "packages").mkdir()
    shutil.copyfile(package, path / "packages" / FILE)
    texts = [(ROOT / f).read_text(encoding="utf-8") for f in DOCS]
    for text in texts:
        check(f'dotnet add package {NAME} --version "[{VERSION}]" --source' in text and FILE in text,
              "Installation instructions name a different package")
        upgrade, = (line for line in text.splitlines() if "--upgrade-from" in line)
        check(all(version in upgrade for version in UPGRADES) and VERSION not in upgrade,
              "The migration instructions must use supported writer versions")
    for api in ("API.md", "API.ja.md"):
        check(UPGRADES[-1] in (ROOT / api).read_text(encoding="utf-8"), "Missing migration from the last candidate")
    blocks = [re.findall(r"```(\w+)\n(.*?)\n```", text, re.S) for text in texts]
    check(blocks[0] == blocks[1], "README code or output differs by language")
    examples = [body for lang, body in blocks[0] if lang == "csharp"]
    outputs = [body for lang, body in blocks[0] if lang == "text"]
    programs = ("Counter", "Edits", "Recovery", "Local", "Indexed", "Group")
    check(len(examples) == len(outputs) == len(programs) + 1, "Expected seven documented programs")
    for example, name in zip(examples, programs):
        check(example == (ROOT / "samples" / name / "Program.cs").read_text(encoding="utf-8").strip(),
              f"{name} source and README disagree")
    reference = f'<PackageReference Include="{NAME}" Version="[{VERSION}]" />'
    project = f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    {reference}
  </ItemGroup>
</Project>"""
    for index, (example, expected) in enumerate(zip(examples, outputs)):
        caller = path / f"example{index}"
        caller.mkdir()
        csproj = caller / "App.csproj"
        csproj.write_text(project if index else project.replace(reference, ""), encoding="utf-8")
        if index == 0:
            run(caller, "dotnet", "add", "package", NAME, "--version", f"[{VERSION}]",
                "--source", path / "packages")
            restored = ET.parse(csproj).find(f".//PackageReference[@Include='{NAME}']")
            check(restored is not None and restored.get("Version") == f"[{VERSION}]",
                  "NuGet did not pin the documented version")
        (caller / "Program.cs").write_text(example, encoding="utf-8")
        name = programs[index] if index < len(programs) else None
        if name in ("Recovery", "Indexed"):
            shutil.copyfile(ROOT / "samples/Operations/Business.cs", caller / "Business.cs")
        if name in ("Indexed", "Group") and not sys.platform.startswith("linux"):
            continue
        dll = build(caller, "App", binary)
        check(run(caller, "dotnet", dll) == expected, f"Unexpected README output {index}")

    # In the last, previously successful project, change only the types of the event and command.
    (caller / "Program.cs").write_text('''using Immutive.StateMachines;
var m = new Transition<int, int>(0, (s, i) => Decision.Accept(s + i));
m.Start().Handle("invalid");
var wrong = Decision.Accept<int, string>(1, 42);
''', encoding="utf-8")
    failure = subprocess.run(["dotnet", "build", "--no-restore", "-c", "Release", "-v", "quiet"],
                             cwd=caller, text=True, capture_output=True, timeout=180)
    for line in (3, 4):
        check(failure.returncode and re.search(rf"Program.cs\({line},\d+\): error CS1503", failure.stdout),
              failure.stdout + failure.stderr)
    print("Both READMEs matched. Standalone apps passed. Wrong event and command rejected.")


def check_unpacked(folder, package, binary):
    # Exercise the documented download-only path without the source tree's NuGet.Config.
    with ZipFile(package) as archive:
        for name in archive.namelist():
            if name == "Directory.Build.props" or name.startswith("samples/"):
                archive.extract(name, folder)
    env = dict(os.environ, NUGET_PACKAGES=str(folder / "cache"))
    run(folder, "dotnet", "restore", "samples/Workflows", "--source", package.parent, env=env)
    result = run(folder, "dotnet", "run", "-c", "Release", "--no-restore", "--project",
                 "samples/Workflows", "--", "grid", "first-plan", "new", "20", "1", "5", env=env)
    check(result == "grid completed 1, current version 1", "Packaged workflow did not commit")
    check((folder / "samples/Workflows/bin/Release/net10.0" / DLL).read_bytes() == binary,
          "Restored workflow loaded a different DLL")
    print("Unpacked workflow restored and ran with just the local package.")


def check_rebuild(work, package, binary):
    # A fresh directory must not change embedded debug paths or the public XML contract.
    folder = work.parent / "second-checkout"
    folder.mkdir()
    for name in ("Directory.Build.props", "NuGet.Config"):
        shutil.copyfile(work / name, folder / name)
    shutil.copytree(work / "src", folder / "src", ignore=shutil.ignore_patterns("bin", "obj"))
    output = build(folder / "src" / NAME, NAME, binary)
    with ZipFile(package) as archive:
        check(output.with_suffix(".xml").read_bytes() == archive.read(f"lib/net10.0/{NAME}.xml"),
              "API documentation changed on rebuild")
    print("DLL and XML matched a clean build in a different directory.")


def check_upgrade(work, previous, binary, rebuilt):
    with ZipFile(previous) as archive:
        metadata = ET.fromstring(archive.read(NAME + ".nuspec")).find("{*}metadata")
        version = metadata.findtext("{*}version")
        check(metadata.findtext("{*}id") == NAME and version in UPGRADES,
              f"Expected {NAME} beta.1, rc.3 or rc.4")
        original = archive.read(f"lib/net10.0/{DLL}")
    check(original != binary, "Both package versions have identical assemblies")
    shutil.copyfile(previous, work / "packages" / f"{NAME}.{version}.nupkg")
    caller = work / "old-client"
    shutil.copytree(work / "tests/Upgrade", caller, ignore=shutil.ignore_patterns("bin", "obj"))
    symbol = "RC4" if version == "0.1.0-rc.4" else "LEGACY"
    old = build(caller, "Upgrade", original, f"-p:StateMachinesVersion={version}", f"-p:DefineConstants={symbol}")
    stores = ["file", "indexed"] if sys.platform.startswith("linux") else ["file"]
    for store in stores:
        target = work / f"upgrade-{store}"
        run(work, "dotnet", old, "write", store, target)
        if store == "file":
            expected = base64.b64decode((caller / "beta1.log.b64").read_bytes())
            check((target / "host.log").read_bytes() == expected, "Beta file fixture changed")
        run(work, "dotnet", rebuilt, "read", store, target)
        print(f"{store} rebuilt: {version} -> {VERSION} passed.")


def measure(folder, dll):
    folder.mkdir(parents=True, exist_ok=True)
    environment = dict(os.environ, DOTNET_TieredCompilation="0")
    if hasattr(os, "sched_setaffinity"):
        os.sched_setaffinity(0, {min(os.sched_getaffinity(0))})
    rows = []
    for process in range(5):
        samples = run(dll.parent, "dotnet", dll, env=environment)
        batch = list(csv.DictReader(samples.splitlines()))
        check(len(batch) == 10 * 16, "Missing benchmark pairs")
        rows.extend(dict(process=process, **sample) for sample in batch)
    costs = []
    for case in dict.fromkeys(row["case"] for row in rows):
        group = [r for r in rows if r["case"] == case]
        check(len(group) == 80 and len({r["checksum"] for r in group}) == 1, "Inconsistent samples")
        ratios = [float(r["api_ns"]) / float(r["hand_ns"]) for r in group]
        costs.append(dict(case=case, pairs=len(group),
                          hand_ns=f'{median(float(r["hand_ns"]) for r in group):.2f}',
                          api_ns=f'{median(float(r["api_ns"]) for r in group):.2f}',
                          paired_ratio=f"{median(ratios):.2f}",
                          hand_max_bytes=max(int(r["hand_bytes"]) for r in group),
                          api_max_bytes=max(int(r["api_bytes"]) for r in group)))
    for name, data in (("samples", rows), ("costs", costs)):
        with (folder / f"{name}.csv").open("w", newline="", encoding="utf-8") as f:
            writer = csv.DictWriter(f, fieldnames=list(data[0]), lineterminator="\n")
            writer.writeheader()
            writer.writerows(data)
    print((folder / "costs.csv").read_text(encoding="utf-8"))


def main():
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("--rebuild-only", action="store_true",
                      help="Only compare isolated source builds when the consumer tests run separately")
    args.add_argument("--package", type=Path, help="Use this local .nupkg instead of building one")
    args.add_argument("--output", type=Path, help="Copy the verified package into this folder")
    args.add_argument("--upgrade-from", type=Path, help="Also run a trusted local beta.1, rc.3 or rc.4 writer and the migrated client")
    args.add_argument("--measure", type=Path, help="Write benchmark samples and medians to this folder")
    args.add_argument("--z3", help="Also check symbolic claims and all exported replay decisions with Z3")
    args.add_argument("--repo", type=Path, help="Also check the samples with the analyzers in this Immutive checkout")
    options = args.parse_args()
    if options.rebuild_only and any(value for key, value in vars(options).items() if key != "rebuild_only"):
        args.error("--rebuild-only cannot be combined with package or consumer checks")
    if options.measure and not sys.platform.startswith("linux"):
        args.error("Storage benchmarks require Linux and SQLite.")
    with TemporaryDirectory() as temp:
        work = Path(temp).resolve() / "source"
        work.mkdir()
        shutil.copyfile(ROOT / "global.json", work.parent / "global.json")
        for name in ("Directory.Build.props", "NuGet.Config", *GUIDES, "LICENSE"):
            shutil.copyfile(ROOT / name, work / name)
        directories = ["tests", "samples", "benchmarks"]
        if options.package is None:
            directories.extend(("src", "skills"))
        for name in directories:
            shutil.copytree(ROOT / name, work / name, ignore=shutil.ignore_patterns(
                "bin", "obj", "__pycache__", "artifacts", "packages"))
        package = work / "packages" / FILE
        package.parent.mkdir()
        if options.package is None:
            start = perf_counter()
            pack = ["dotnet", "pack", "src/" + NAME, "-c", "Release"]
            subprocess.run(pack, cwd=work, check=True, timeout=180)
            print(f"Pack incl. restore {(perf_counter()-start)*1000:.0f} ms")
        else:
            shutil.copyfile(options.package, package)
        binary = inspect_package(package)
        if options.package is None:
            check_rebuild(work, package, binary)
            if options.rebuild_only:
                return
        check_readmes(work.parent / "standalone", package, binary)
        check_unpacked(work.parent / "unpacked", package, binary)
        upgraded = build(work / "tests/Upgrade", "Upgrade", binary)
        subprocess.run(["dotnet", upgraded], cwd=work, check=True, timeout=60)
        if options.upgrade_from:
            check_upgrade(work, options.upgrade_from, binary, upgraded)
        independent = build(work / "samples/Independent", "Independent", binary)
        check(run(work, "dotnet", independent) == "east Completed 2\nwest NeedsReview",
              "Expected progress while another receiver was stopped")
        for app in ("samples/Counter", "samples/Operations", "samples/Recovery", "samples/Local",
                    "samples/Verification", "samples/Commands", "tests/CommandChecks",
                    "tests/Handling", "tests/ModelChecking", "tests/Contracts", "tests/Assumptions", "tests/Workflows"):
            dll = build(work / app, next((work / app).glob("*.csproj")).stem, binary)
            subprocess.run(["dotnet", dll], cwd=work, check=True, timeout=120)
        v2 = build(work / "tests/RestartV2", "RestartV2", binary)
        subprocess.run([sys.executable, "-B", "tests/RestartV2/restart.py", v2], cwd=work,
                       check=True, timeout=240)
        disk = build(work / "tests/Disk", "Disk", binary)
        subprocess.run([sys.executable, "-B", "tests/Disk/check.py", disk], cwd=work,
                       check=True, timeout=240)
        if sys.platform.startswith("linux"):
            for app in ("Indexed", "Group"):
                dll = build(work / "samples" / app, app, binary)
                subprocess.run(["dotnet", dll], cwd=work, check=True, timeout=120)
            indexed = build(work / "tests/IndexedCrash", "IndexedCrash", binary)
            subprocess.run([sys.executable, "-B", "tests/IndexedCrash/check.py", indexed], cwd=work,
                           check=True, timeout=300)
            group_crash = build(work / "tests/GroupCrash", "GroupCrash", binary)
            subprocess.run([sys.executable, "-B", "tests/GroupCrash/check.py", group_crash], cwd=work,
                           check=True, timeout=300)
            for name in ("GroupContracts", "GroupEdges", "GroupCost"):
                group_app = build(work / "tests" / name, name, binary)
                subprocess.run(["dotnet", group_app], cwd=work, check=True, timeout=120)
            hand = build(work / "tests/IndexedCost", "IndexedCost", binary)
            subprocess.run(["dotnet", hand], cwd=work, check=True, timeout=120)
            scale = build(work / "tests/IndexedScale", "IndexedScale", binary)
            subprocess.run([sys.executable, "-B", "tests/IndexedScale/measure.py", scale, work / "small", "--small"],
                           cwd=work, check=True, timeout=180)
        integration = build(work / "tests/Integration", "Integration", binary)
        csv_path = work / "window.csv"
        generated = work / "tests/Generated/ReplayRegression.cs"
        subprocess.run(["dotnet", integration, csv_path, generated], cwd=work, check=True,
                       env=dict(os.environ, DOTNET_TieredCompilation="0"), timeout=90)
        check(csv_path.read_text(encoding="utf-8") == (ROOT / "analysis/Proof/window.csv").read_text(encoding="utf-8"),
              "Retry decisions changed. Recheck the arrival model before updating the fixture.")
        check(generated.read_text(encoding="utf-8") ==
              (ROOT / "tests/Generated/ReplayRegression.cs").read_text(encoding="utf-8"),
              "Generated regression changed")
        regression = build(work / "tests/Generated", "Generated", binary)
        subprocess.run(["dotnet", regression], cwd=work, check=True, timeout=60)
        if options.z3:
            subprocess.run([sys.executable, "-B", ROOT / "analysis/Proof/check.py", "--z3", options.z3,
                            "--csv", csv_path], check=True, timeout=180)
        if options.repo:
            subprocess.run([sys.executable, "-B", ROOT / "analysis/Static/check.py", "--repo", options.repo,
                            "--package", package], check=True, timeout=240)
        benchmark = build(work / "benchmarks", "Benchmarks", binary)
        profile = build(work / "tests/CostProfile", "CostProfile", binary)
        if options.measure:
            disk_cost = build(work / "tests/DiskCost", "DiskCost", binary)
            samples = run(work, "dotnet", disk_cost, env=dict(os.environ, DOTNET_TieredCompilation="0"))
            options.measure.mkdir(parents=True, exist_ok=True)
            (options.measure / "profile.csv").write_text(
                run(work, "dotnet", profile, env=dict(os.environ, DOTNET_TieredCompilation="0")) + "\n",
                encoding="utf-8")
            raw = options.measure.resolve() / "group-cost.csv"
            with raw.open("w", encoding="utf-8") as stream:
                subprocess.run(["dotnet", group_app, "--measure", raw.parent], cwd=work, check=True,
                               stdout=stream, env=dict(os.environ, DOTNET_TieredCompilation="0"), timeout=600)
            summary = run(work, sys.executable, "-B", "tests/GroupCost/summarize.py", raw)
            (options.measure / "group-cost-summary.csv").write_text(summary + "\n", encoding="utf-8")
            measure(options.measure, benchmark)
            raw = options.measure.resolve() / "indexed-cost.csv"
            raw.write_text(run(work, "dotnet", hand, "--measure",
                               env=dict(os.environ, DOTNET_TieredCompilation="0")) + "\n", encoding="utf-8")
            summary = run(work, sys.executable, "-B", "tests/IndexedCost/summarize.py", raw)
            (options.measure / "indexed-cost-summary.csv").write_text(summary + "\n", encoding="utf-8")
            (options.measure / "disk-cost.csv").write_text(samples + "\n", encoding="utf-8")
        else:
            run(work, "dotnet", profile, "--smoke")
            run(work, "dotnet", benchmark, env=dict(os.environ, DOTNET_TieredCompilation="0"))
        if options.output:
            options.output.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(package, options.output / FILE)
        print(f"Verified {FILE}.")


if __name__ == "__main__":
    main()
