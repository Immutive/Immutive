"""Run from this folder. All local feeds, package caches and projects are under obj/."""
import csv
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile
from xml.sax.saxutils import quoteattr

HERE = Path(__file__).resolve().parent
(HERE / "obj").mkdir(exist_ok=True)
root = Path(tempfile.mkdtemp(dir=HERE / "obj"))
feed = root / "feed"
feed.mkdir()
print(f"Scratch files: {root}", flush=True)
(root / "NuGet.Config").write_text(
    '<configuration><packageSources><clear/><add key="local" value="feed"/></packageSources></configuration>')
env = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_USE_MSBUILD_SERVER="0", NUGET_PACKAGES=str(root / "nuget"),
           DOTNET_NOLOGO="1", DOTNET_CLI_UI_LANGUAGE="en")
tfms = ("net10.0", "net11.0")
for src in HERE.glob("*.cs"):
    shutil.copyfile(src, root / src.name)
# Use the exact two interfaces from the baseline without adding the factory-backed list.
baseline = HERE.parents[3] / "products/ValueCollections/src/Immutive.ValueCollections/Interfaces.cs"
contract = baseline.read_text().split("/// <summary>An immutable list with ordered value equality")[0]
assert contract.count("public interface ") == 2
(root / "Value.cs").write_text(contract)
(root / "Directory.Build.props").write_text(f"""<Project>
  <PropertyGroup>
    <TargetFrameworks>{';'.join(tfms)}</TargetFrameworks>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <PackageOutputPath>$(MSBuildThisFileDirectory)feed</PackageOutputPath>
    <EnableSourceControlManagerQueries>false</EnableSourceControlManagerQueries>
    <UseAppHost>false</UseAppHost>
    <Deterministic>true</Deterministic>
    <DebugType>none</DebugType>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
</Project>
""")


def run(*args, failure=None):
    cmd = ["dotnet", *map(str, args)]
    p = subprocess.run(cmd, cwd=root, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    if (p.returncode != 0 if not failure else (not p.returncode or failure not in p.stdout)):
        raise RuntimeError(f"{cmd}\n{p.stdout}")
    return p.stdout.strip()


jobs = {}


def project(name, version, files, refs=None, defines="", exe=False):
    project_name = name if version == "1.0.0" else f"{name}-{version}"
    p = root / f"{name}-{version}" / f"{project_name}.csproj"
    p.parent.mkdir()
    deps = "".join(f'<PackageReference Include="{dep}" Version="{spec}" />' for dep, spec in (refs or {}).items())
    compiles = "".join(f'<Compile Include="../{src}.cs" />' for src in files)
    p.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <Version>{version}</Version>
    <AssemblyName>{name}</AssemblyName>
    <PackageId>{name}</PackageId>
    <DefineConstants>$(DefineConstants);{defines}</DefineConstants>
    <OutputType>{'Exe' if exe else 'Library'}</OutputType>
  </PropertyGroup>
  <ItemGroup>{deps}{compiles}</ItemGroup>
</Project>
""")
    jobs[p] = name, version, files, refs or {}, defines, exe
    return p


def batch(label, projects, action):
    print(label, len(projects), flush=True)
    content = "".join(f'<Project Path={quoteattr(p.relative_to(root).as_posix())} />' for p in projects)
    sln = root / f"{label}.slnx"
    sln.write_text(f'<Solution>{content}</Solution>')
    if label != "packages":
        run("restore", sln, "-m:1", "-v:q")
    manifests = []
    for path in projects:
        name, version, files, refs, defines, exe = jobs[path]
        assets = json.loads((path.parent / "obj/project.assets.json").read_text())["targets"] if refs else {}
        for tfm in tfms:
            out = path.parent / "bin/Release" / tfm
            out.mkdir(parents=True)
            references = list(framework[tfm])
            for key, info in assets.get(tfm, {}).items():
                file = root / "nuget" / key.lower() / next(iter(info["compile"]))
                references.append(str(file))
                if exe:
                    shutil.copyfile(file, out / file.name)
            manifests.append(dict(Name=name, Version=version, Exe=exe,
                                  Files=[f"{src}.cs" for src in files], Symbols=defines.split(";") if defines else [],
                                  References=references, Output=str(out / (name + ".dll"))))
            if exe:
                runtime = {"runtimeOptions": {"tfm": tfm, "framework": {
                    "name": "Microsoft.NETCore.App", "version": tfm[3:] + ".0"}}}
                (out / (name + ".runtimeconfig.json")).write_text(json.dumps(runtime))
    manifest = root / (label + ".json")
    manifest.write_text(json.dumps(manifests))
    run(HERE / "driver/bin/Release/net11.0/Driver.dll", manifest)
    if action == "pack":
        for path in projects:
            name, version, _, refs, _, _ = jobs[path]
            dependencies = "".join(f'<dependency id="{dep}" version="{spec}"/>' for dep, spec in refs.items())
            nuspec = (f'<package><metadata><id>{name}</id><version>{version}</version>'
                      f'<authors>Local</authors><description>Layout experiment</description>'
                      f'<dependencies>{dependencies}</dependencies></metadata></package>')
            with zipfile.ZipFile(feed / f"{name}.{version}.nupkg", "w") as package:
                package.writestr(name + ".nuspec", nuspec)
                for tfm in tfms:
                    package.write(path.parent / "bin/Release" / tfm / (name + ".dll"), f"lib/{tfm}/{name}.dll")


def write_csv(file, header, rows):
    with (root / file).open("w", newline="") as f:
        writer = csv.writer(f, lineterminator="\n")
        writer.writerow(header.split())
        writer.writerows(rows)


v1, v11, v2 = "1.0.0", "1.1.0", "2.0.0"
pin, major, minimum = "[1.0.0,2.0.0)", "[2.0.0,3.0.0)", "[1.0.0,)"
first, second, third = [], [], []
clients, hosts = {}, {}
for layout in "ABC":
    stem = f"Study.{layout}."
    values, ordered = stem + "Values", stem + "Ordered"
    if layout == "A":
        val = seq = stem + "Contracts"
        for ver, define in [(v1, ""), (v2, "MAJOR")]:
            first.append(project(val, ver, ["Value", "Sorted"], defines=define))
    elif layout == "B":
        val, seq = stem + "ValueContracts", stem + "OrderContracts"
        first.append(project(val, v1, ["Value"]))
        for ver, define in [(v1, ""), (v2, "MAJOR")]:
            first.append(project(seq, ver, ["Sorted"], defines=define))
    else:
        val, seq = values, ordered

    # The implementation lives in a separate package in A and B.
    split = layout != "C"
    step = second if split else first
    for ver, define in [(v1, ""), (v11, "NEXT")]:
        # Lower bound only so this implementation can also be used with common contracts 2.
        step.append(project(values, ver, ["Values"] if split else ["Value", "Values"],
                            {val: minimum} if split else {}, define))
    for ver, define in [(v1, ""), (v2, "MAJOR")]:
        step.append(project(ordered, ver, ["Ordered"] if split else ["Sorted", "Ordered"],
                            {seq: pin if ver == v1 else major} if split else {}, define))

    for mode, spec, defs in [("Value", {val: pin}, "VALUE"),
                             ("Order", {seq: pin}, "ORDER"),
                             ("Both", {val: pin, seq: pin}, "VALUE;ORDER"),
                             ("Flexible", {val: minimum}, "VALUE")]:
        client = project(stem + mode, v1, ["Client"], spec, defs)
        clients[layout, mode] = client
        second.append(client)
    for mode in ("Base", "Replace", "Pinned", "Flexible"):
        upgrade = mode in ("Pinned", "Flexible")
        refs = {values: v11 if mode == "Replace" else v1, ordered: v2 if upgrade else v1}
        refs[stem + ("Flexible" if mode == "Flexible" else "Value")] = v1
        if not upgrade:
            refs[stem + "Order"] = v1
            refs[stem + "Both"] = v1
        host = project(stem + mode + "Host", v1, ["Host"], refs, "MAJOR" if upgrade else "", True)
        hosts[layout, mode] = host
        if (layout, mode) != ("A", "Pinned"):
            third.append(host)

print("SDK", run("--version"), flush=True)
sdk = Path(shutil.which("dotnet")).resolve().parent
framework = {}
for tfm in tfms:
    pack = sdk / "packs/Microsoft.NETCore.App.Ref"
    folder = max(pack.glob(tfm[3:] + ".*"), key=lambda d: tuple(map(int, d.name.split(".")))) / "ref" / tfm
    framework[tfm] = [str(file) for file in sorted(folder.glob("*.dll"))]
batch("packages", first, "pack")
batch("consumers", second, "pack")
# Strict pin on the old value consumer and an incompatible lower bound on the new ordered implementation.
conflict = run("restore", hosts["A", "Pinned"], failure="NU1608")
(root / "conflict.txt").write_text("".join(line.replace(str(root), "SCRATCH") + "\n"
                                         for line in conflict.splitlines() if "NU1608" in line))
batch("applications", third, "build")

rows = []
for (layout, mode), path in clients.items():
    if mode == "Flexible":
        continue
    assets = json.loads((path.parent / "obj/project.assets.json").read_text())["targets"]
    for tfm in tfms:
        packages = assets[tfm]
        expected = 1 if mode != "Both" or layout == "A" else 2
        assert len(packages) == expected, packages.keys()
        assert all(key.endswith("/1.0.0") for key in packages)
        out = path.parent / "bin/Release" / tfm
        dll_bytes = 0
        for key, data in packages.items():
            assert data["type"] == "package" and len(data["compile"]) == 1
            dll = (root / "nuget" / key.lower() / next(iter(data["compile"])))
            dll_bytes += dll.stat().st_size
        rows.append([layout, mode, tfm, "|".join(sorted(packages)), len(packages), dll_bytes,
                     (out / (path.stem + ".dll")).stat().st_size])
write_csv("closure.csv", "layout client tfm compile_closure packages dependency_dll_B client_dll_B", rows)

rows = []
for (layout, mode), path in hosts.items():
    if (layout, mode) == ("A", "Pinned"):
        continue
    assets = json.loads((path.parent / "obj/project.assets.json").read_text())["targets"]
    for tfm in tfms:
        out = path.parent / "bin/Release" / tfm
        deps = assets[tfm]
        result = run(out / (path.stem + ".dll"))
        ver = v11 if mode == "Replace" else v1
        seq_ver = v2 if mode in ("Pinned", "Flexible") else v1
        assert result == f"equal=3 ordered=1 valueProvider={ver}.0 orderProvider={seq_ver}.0", result
        for (candidate, _), client in clients.items():
            if candidate == layout and client.stem + "/" + v1 in deps:
                dll = client.stem + ".dll"
                # Prove that the app uses byte-identical precompiled client assemblies.
                assert (out / dll).read_bytes() == (client.parent / "bin/Release" / tfm / dll).read_bytes()
        rows.append([layout, mode, tfm, "|".join(sorted(deps)), len(deps), result])
write_csv("hosts.csv", "layout host tfm closure packages result", rows)
print("PASS. Inspect closure.csv, hosts.csv, conflict.txt under", root)
