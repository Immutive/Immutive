"""Connect the shipped API inventory to declarations, consumers and measured example lines."""
from collections import defaultdict
from hashlib import sha256
import json
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
REFERENCE = ROOT / "website/reference"
sys.path.append(str(ROOT / "eng"))
from package_set import INVARIANTS, NAME as CORE, project_name  # noqa: E402

SOURCE = "https://github.com/Immutive/StructuralView/blob/"
CACHE = ROOT / "artifacts/website-bindings"


def fingerprint(version, packages):
    sdk = subprocess.check_output(["dotnet", "--version"], cwd=ROOT, text=True).strip()
    digest = sha256(json.dumps([sdk, version, sorted(packages)]).encode())
    files = [Path(__file__), ROOT / "global.json"]
    for folder in ["", "src", "examples", "tests", "eng", "site", "website"]:
        for base, dirs, names in os.walk(ROOT / folder):
            dirs[:] = sorted(d for d in dirs if folder and d not in {"bin", "obj", "node_modules", ".git"})
            for name in sorted(names):
                if name.endswith((".csproj", ".cs", ".razor", ".props", ".targets", ".resx")) or name == "NuGet.Config":
                    files.append(Path(base) / name)
    for path in files:
        digest.update(path.relative_to(ROOT).as_posix().encode() + b"\0" + sha256(path.read_bytes()).digest())
    return digest.hexdigest()


def consumers(tmp, packages):
    """Compile only consumers whose product dependencies are present in this version."""
    projects = {ROOT / "website/sample/Review.csproj"}
    for package in packages:
        project = project_name(package)
        projects.add(ROOT / "src" / project / f"{project}.csproj")

    def available(project):
        if project.parent.parent == ROOT / "src":
            return (project.stem == "StructuralView.Generator" or project in projects or
                    (project.stem == INVARIANTS + ".Generator" and INVARIANTS in packages))
        return all(available((project.parent / ref.get("Include")).resolve())
                   for ref in ET.parse(project).iter("ProjectReference"))

    for group in ("examples/*", "tests/*", "site/RunExamples", "site/Playground.Tests", "website/ui/*", "website/invariants"):
        for project in ROOT.glob(group + "/*.csproj"):
            if project.stem != "StructuralView.AotSmoke" and available(project):
                projects.add(project)
    if CORE + ".Blazor" in packages:
        # Same render harness as eng/verify_editing.py. Keep original paths (also for Razor #line).
        ui = tmp / "Ui.csproj"
        host = ET.Element("Project", Sdk="Microsoft.NET.Sdk.Razor")
        props = ET.SubElement(host, "PropertyGroup")
        for key, value in dict(TargetFramework="net10.0", OutputType="Exe", EnableDefaultItems="false",
                               Nullable="enable", ImplicitUsings="enable").items():
            ET.SubElement(props, key).text = value
        items = ET.SubElement(host, "ItemGroup")
        ET.SubElement(items, "FrameworkReference", Include="Microsoft.AspNetCore.App")
        for name in ("eng/EditingRender.cs", "eng/ManualShipment.cs"):
            ET.SubElement(items, "Compile", Include=str(ROOT / name))
        for name in ("site/Playground/GeneratedEditorDemo.razor", "eng/BlazorModes/Client/Editor.razor"):
            ET.SubElement(items, "RazorComponent", Include=str(ROOT / name), Link=Path(name).name)
        for name in ("examples/EditingDomain", "src/StructuralView.Blazor", "src/StructuralView.Generator"):
            ref = ET.SubElement(items, "ProjectReference", Include=str(ROOT / name / (Path(name).name + ".csproj")))
            if name.endswith(".Generator"):
                ref.set("OutputItemType", "Analyzer")
                ref.set("ReferenceOutputAssembly", "false")
        ET.ElementTree(host).write(ui, encoding="utf-8")
        projects.add(ui)
    return sorted(projects)


def compile_projects(tmp, version, packages):
    # One isolated graph; collecting each project with a separate dotnet build is much slower.
    entry = tmp / "Bindings.csproj"
    aggregate = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
    props = ET.SubElement(aggregate, "PropertyGroup")
    desktop = any(p.endswith((".WinForms", ".Wpf")) for p in packages)
    ET.SubElement(props, "TargetFramework").text = "net10.0-windows" if desktop else "net10.0"
    ET.SubElement(props, "EnableWindowsTargeting").text = "true"
    ET.SubElement(props, "EnableDefaultItems").text = "false"
    items = ET.SubElement(aggregate, "ItemGroup")
    for target in consumers(tmp, packages):
        ET.SubElement(items, "ProjectReference", Include=str(target), ReferenceOutputAssembly="false")
    ET.ElementTree(aggregate).write(entry, encoding="utf-8")
    subprocess.run(["dotnet", "build", entry, "-c", "Release", "-v:q", "-m:1", "--artifacts-path", tmp / "build",
                    "-p:EmitCompilerGeneratedFiles=true", f"-p:WebsiteInputs={tmp}",
                    f"-p:CustomAfterMicrosoftCommonTargets={REFERENCE / 'Bindings.targets'}",
                    f"-p:SampleEditing={CORE + '.Editing' in packages}",
                    f"-p:SampleValidation={CORE + '.Validation' in packages}",
                    *([] if version == "next" else [f"-p:SampleVersion={version}"])], cwd=ROOT, check=True)
    binaries = {}
    # Adapt MSBuild output to the same input format as eng/trace_roslyn.py.
    for path in tmp.glob("*.inputs"):
        name, lang, output, generated, target, *lines = path.read_text(encoding="utf-8-sig").splitlines()
        if name == "Bindings":
            continue
        binaries[name] = Path(target)
        props = dict(AssemblyName=name, LangVersion=lang, OutputType=output, CompilerGeneratedFilesOutputPath=generated,
                     DefineConstants=";".join(line for line in lines if not line.startswith(("C:", "R:"))))
        items = {kind: [dict(FullPath=line[2:]) for line in lines if line.startswith(prefix)]
                 for kind, prefix in [("Compile", "C:"), ("ReferencePath", "R:")]}
        path.with_suffix(".inputs.json").write_text(json.dumps(dict(Properties=props, Items=items)), encoding="utf-8")
    if missing := set(packages) - binaries.keys():
        raise ValueError(f"Missing declaration inputs: {sorted(missing)}")
    return binaries


def measured(tmp, binaries):
    # Use site/verify_examples.py's pinned Coverlet tool; never reuse a previous run's hits.
    folder = ROOT / "artifacts/playground-tools"
    tool = folder / ("coverlet.exe" if os.name == "nt" else "coverlet")
    if not tool.is_file():
        subprocess.run(["dotnet", "tool", "install", "coverlet.console", "--version", "6.0.4",
                        "--tool-path", folder], cwd=ROOT, check=True)
    hits = set()
    probes = [("Review", "Review", f'--snapshots "{tmp / "snapshots"}"'),
              ("RunExamples", "Scenarios", "--check"), ("Workflows", "Workflows", "--check"),
              ("Ui", "Ui", "--views"), ("Factories", "Factories", "")]
    for host, module, args in probes:
        if host not in binaries:
            continue
        binary = binaries[host]
        report = tmp / f"{module}.coverage.json"
        subprocess.run([tool, binary, "--target", "dotnet", "--targetargs", f'"{binary}" {args}',
                        "--include-test-assembly", "--include", f"[{module}]*", "--exclude-assemblies-without-sources",
                        "None", "--format", "json", "--output", report], cwd=ROOT, check=True)
        data = json.loads(report.read_bytes())[module + ".dll"]
        for source, classes in data.items():
            file = source.replace("\\", "/").removeprefix("/_/").removeprefix(ROOT.as_posix() + "/")
            for methods in classes.values():
                for method in methods.values():
                    hits.update((module, file, int(line)) for line, count in method["Lines"].items() if count > 0)
        if not any(project == module for project, _, _ in hits):
            raise ValueError(f"No executed lines found for {module}")
    return hits


def collect(bindings, measured_lines):
    evidence = defaultdict(lambda: defaultdict(set))
    for hit in bindings:
        project, file, line, kind = (hit[key] for key in ("Project", "File", "Line", "Kind"))
        if kind == "source":
            target = "source"
        elif file.startswith(("tests/", "site/Playground.Tests/")):
            target = "test"
        else:
            target = "sample"
        item = evidence[hit["Package"], hit["Id"]]
        item[target].add((file, line))
        if target == "sample" and kind in {"call", "owner", "constant"} and (project, file, line) in measured_lines:
            item["executed"].add((file, line))
    return [dict(package=package, id=key, links={k: sorted(v) for k, v in sites.items()})
            for (package, key), sites in sorted(evidence.items())]


def analyze(version, packages):
    key = fingerprint(version, packages)
    CACHE.mkdir(parents=True, exist_ok=True)
    cache = CACHE / f"{version}.json"
    if cache.exists():
        previous = json.loads(cache.read_bytes())
        if previous["key"] == key:
            return previous["records"]
    with TemporaryDirectory() as temp:
        tmp = Path(temp)
        (tmp / "packages.txt").write_text("\n".join(packages), encoding="utf-8")
        binaries = compile_projects(tmp, version, packages)
        subprocess.run(["dotnet", REFERENCE / "bin/Release/net11.0/Reference.dll", "--bindings", tmp],
                       cwd=ROOT, check=True)
        bindings = json.loads((tmp / "bindings.json").read_bytes())
        records = collect(bindings, measured(tmp, binaries))
        if key != fingerprint(version, packages):
            raise ValueError("Inputs changed while measuring API usage. Run the website build again.")
        with TemporaryDirectory(dir=CACHE) as staging:
            path = Path(staging) / cache.name
            path.write_text(json.dumps(dict(key=key, records=records)), encoding="utf-8")
            path.replace(cache)
    return records


def attach(types, version, sha, packages, invariants=None):
    """Join by assembly and exact XML ID. Prefer current website examples and distinct source files."""
    records = {(r["package"], r["id"]): r["links"] for r in analyze(version, packages)}
    source_lines = {}

    def declaration(file, line):
        # Roslyn measured line numbers in the StructuralView checkout. Do not relabel a
        # declaration with a different Invariants commit unless its source line still matches.
        if file not in source_lines:
            from difflib import SequenceMatcher
            local = (ROOT / file).read_bytes().splitlines()
            tagged = subprocess.check_output(["git", "show", f"{invariants['sha']}:{file}"], cwd=ROOT).splitlines()
            blocks = SequenceMatcher(None, local, tagged, autojunk=False).get_matching_blocks()
            source_lines[file] = {a + i + 1: b + i + 1 for a, b, count in blocks for i in range(count)}
        if line not in source_lines[file]:
            raise ValueError(f"Check Invariants declaration against the released source: {file}:{line}")
        return source_lines[file][line]

    def links(locations, dependency):
        files = {}
        for file, line in sorted(locations, key=lambda p: (not p[0].startswith(("website/", "eng/BlazorModes/")),
                                                          p[0].startswith("site/"), p[0], p[1])):
            commit = sha
            if dependency:
                commit = invariants["sha"]
                if commit != sha:
                    line = declaration(file, line)
            files.setdefault(file, f"{SOURCE}{commit}/{file}#L{line}")
        return list(files.values())[:3]

    for entry in types:
        for item in [entry, *entry["members"]]:
            sites = records.get((entry["package"], item["id"]), {})
            if not sites.get("source"):
                raise ValueError(f"Missing declaration for {entry['package']} {item['id']}")
            item["evidence"] = {kind: links(sites.get(kind, []),
                                            kind == "source" and entry["package"] == INVARIANTS and invariants)
                                for kind in ("source", "sample", "test", "executed")}
