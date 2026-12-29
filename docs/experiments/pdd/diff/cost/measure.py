"""Reproduce local Invariants package, consumer and opt-in comparison costs."""
import argparse
from hashlib import sha256
import os
from pathlib import Path
from shutil import copyfile
from statistics import median
import subprocess
import sys
from tempfile import TemporaryDirectory
from time import perf_counter
from xml.etree import ElementTree as ET
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
TOOL = "tools/CompareInvariants.cs.txt"
PID = "Immutive.Invariants"
SERVER = ("-m:1", "--disable-build-servers")
BUILD = ("build", "-c", "Release", "--no-restore", *SERVER)
OUT = Path("bin/Release/net10.0")
ROUNDS = 6


def dotnet(cwd, *args, code=0, cache=None):
    env = os.environ.copy()
    if cache:
        env["NUGET_PACKAGES"] = str(cache)
    start = perf_counter()
    result = subprocess.run(["dotnet", *args], env=env, cwd=cwd, text=True,
                            capture_output=True, timeout=180)
    ms = (perf_counter() - start) * 1000
    if result.returncode != code:
        raise RuntimeError((args, result.returncode, result.stdout, result.stderr))
    return ms, result.stdout.strip()


def need(value, message):
    if not value:
        raise RuntimeError(message)


def package(checkout, temp, side):
    feed = temp / side / "feed"
    feed.mkdir(parents=True)
    with TemporaryDirectory(dir=temp) as staging:
        # Same logical paths and no commit metadata in either embedded PDB.
        export = Path(staging) / "Invariants"
        subprocess.run([sys.executable, "-B", "eng/ci.py", "--export", export],
                       cwd=checkout / "products/Invariants", check=True)
        dotnet(export, "pack", "src/" + PID, "-c", "Release", "-o", feed, *SERVER,
               "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false",
               "-p:ContinuousIntegrationBuild=false", f"-p:PathMap={export}=/_/src")
    path, = feed.glob("*.nupkg")
    with ZipFile(path) as archive:
        files = {key: archive.read(key) for key in archive.namelist()}
        version = ET.fromstring(files[PID + ".nuspec"]).findtext("{*}metadata/{*}version")
        need(version, "Missing package version")
        compressed = archive.getinfo(TOOL).compress_size if TOOL in files else 0
        readmes = sum(archive.getinfo(name).compress_size for name in ("README.md", "README.ja.md"))
    print(side, path.name, path.stat().st_size, "B; payload", sum(map(len, files.values())),
          "B; tool", len(files.get(TOOL, b"")), "B; tool compressed", compressed, "B; docs compressed", readmes, "B")
    return path, files, version


def consumer(directory, pack, strict=False):
    path, payload, version = pack
    project = directory / "app"
    cache = directory / "packages"
    project.mkdir(parents=True)
    template = (HERE / "Consumer.csproj.in").read_text()
    (project / "Consumer.csproj").write_text(template.replace("[VERSION]", f"[{version}]"))
    model = (HERE / "Window.cs").read_text()
    if strict:
        model = model.replace("start <= end", "start < end")
    (project / "Window.cs").write_text(model)
    copyfile(HERE / "Main.cs", project / "Main.cs")
    restore, _ = dotnet(project, "restore", "--source", path.parent, *SERVER, cache=cache)
    unpacked = cache / PID.lower() / version.lower()
    need((unpacked / path.name.lower()).read_bytes() == path.read_bytes(), "Wrong cached package")
    build, _ = dotnet(project, *BUILD, cache=cache)
    output = project / OUT
    before = (output / "Consumer.dll").stat().st_mtime_ns
    repeat, _ = dotnet(project, *BUILD, cache=cache)
    need((output / "Consumer.dll").stat().st_mtime_ns == before, "Unexpected rebuild")
    generated = project / "obj/Release/net10.0/generated"
    files = {str(f.relative_to(generated)): f.read_bytes() for f in generated.rglob("*.cs")}
    need(files, "No generated sources")
    for name, data in payload.items():
        if name.endswith(".dll") or name == TOOL:
            need((unpacked / name).read_bytes() == data, f"Incorrect cache content {name}")
    actual = {f.name: f.read_bytes() for f in output.rglob("*.dll")}
    need(set(actual) == {"Consumer.dll", PID + ".dll"}, "Extra or missing runtime DLL")
    need(actual[PID + ".dll"] == payload["lib/net10.0/" + PID + ".dll"], "Runtime mismatch")
    need(not any(output.rglob(Path(TOOL).name)), "Comparison tool in application output")
    return (restore, build, repeat), files, actual, unpacked


def paired(title, pairs):
    a, b = zip(*pairs)
    diff = [y-x for x, y in pairs]

    def values(items):
        return " ".join(f"{x:.1f}" for x in items)
    print(f"{title} ms | base {values(a)} | new {values(b)} | medians {median(a):.1f} {median(b):.1f}"
          f" | paired diff min/median/max {min(diff):+.1f} {median(diff):+.1f} {max(diff):+.1f}")


def compare_packages(first, second):
    a, b = first[1], second[1]
    need(TOOL not in a and TOOL in b, "Expected the comparison file only in the new package")
    changed = sorted(name for name in set(a) | set(b) if a.get(name) != b.get(name))
    print("changed entries", ", ".join(changed))
    print("delta B", second[0].stat().st_size - first[0].stat().st_size,
          "tool sha256", sha256(b[TOOL]).hexdigest())
    for files in (a, b):
        nuspec = ET.fromstring(files[PID + ".nuspec"])
        need(not nuspec.findall(".//{*}dependency"), "Detected package dependencies")
    print("no package dependencies")
    for name in sorted(k for k in set(a) | set(b) if k.endswith(".dll")):
        need(a[name] == b[name], "Different product binary " + name)
        print("identical", name, len(a[name]), "B sha256", sha256(a[name]).hexdigest())


def normal(temp, first, second):
    pairs = []
    for i in range(ROUNDS+1):
        trial = temp / str(i)
        order = (0, 1) if i % 2 else (1, 0)
        packages = first, second
        samples = {j: consumer(trial / str(j), packages[j]) for j in order}
        a, b = samples[0], samples[1]
        need(a[1] == b[1] and a[2] == b[2], "Different consumer generated code or DLL")
        if i:
            pairs.append((a[0], b[0]))
        else:
            print("identical consumer DLLs and generated sources", len(a[1]), "files",
                  sum(map(len, a[1].values())), "B")
    print("no comparison source in application output")
    for k, label in enumerate(["restore", "build", "no change"]):
        paired(label, [(a[k], b[k]) for a, b in pairs])
    return trial / "0/app" / OUT, trial / "1/app" / OUT, b[3]


def tools(temp, pack, prior, new, unpacked):
    changed = temp / "changed"
    consumer(changed, pack, strict=True)
    strict = changed / "app" / OUT
    for folder, expected in ((prior, 0), (new, 0), (strict, 1)):
        dotnet(folder, "Consumer.dll", code=expected)
    code = unpacked / TOOL
    cache = unpacked.parents[1]
    command = ("run", "--file", code, "--", prior / "Consumer.dll")

    def compare(target, output, exit_code):
        result = dotnet(temp, *command, target / "Consumer.dll", "Delivery.Window",
                        "--test", output, code=exit_code, cache=cache)
        need(output.is_file() == bool(exit_code), "Unexpected regression file state")
        return result
    time, report = compare(strict, temp / "first.cs", 1)
    print(f"explicit first {time:.1f} ms", report.splitlines()[0])
    print(next((s for s in report.splitlines() if "Sampled " in s), report))
    samples = []
    for i in range(ROUNDS):
        cases = [(new, temp / "none.cs", 0), (strict, temp / f"case{i}.cs", 1)]
        order = (1, 0) if i % 2 else (0, 1)
        sample = {j: compare(*cases[j])[0] for j in order}
        need((temp / f"case{i}.cs").read_bytes() == (temp / "first.cs").read_bytes(),
             "Different regression on repeat")
        samples.append((sample[0], sample[1]))
    paired("explicit unchanged/different+write", samples)
    return temp / "first.cs", strict


def regression(source, new, strict):
    code = source.read_bytes()
    print("regression", len(code), "B", len(code.splitlines()), "lines")
    for output, status in [(new, 0), (strict, 7)]:
        project = output.parents[2]
        copyfile(source, project / "Regression.cs")
        cache = project.parent / "packages"
        ms, _ = dotnet(project, *BUILD, "-p:DefineConstants=REGRESSION", cache=cache)
        run, text = dotnet(output, "Consumer.dll", code=status)
        if status:
            need(text == "System.InvalidOperationException", "Unexpected exception " + text)
        print(f"rebuild with regression {ms:.1f} ms, new process {run:.1f} ms exit {status} {text}".strip())
    results = [dotnet(new, "Consumer.dll", "loop")[1].split() for _ in range(ROUNDS)]
    print("regression steady success ns/call median", median(float(a) for a, _ in results),
          "max B/call", max(float(b) for _, b in results), "samples", *[a for a, _ in results])


def main(base, candidate):
    os.environ.update(DOTNET_CLI_USE_MSBUILD_SERVER="0", MSBUILDDISABLENODEREUSE="1",
                      UseSharedCompilation="false", NuGetAudit="false", DOTNET_PROCESSOR_COUNT="2",
                      DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="true")
    with TemporaryDirectory(dir=HERE) as folder:
        temp = Path(folder)
        print("SDK", dotnet(temp, "--version")[1], "pairs", ROUNDS)
        first = package(base, temp, "base")
        second = package(candidate, temp, "new")
        compare_packages(first, second)
        prior, new, unpacked = normal(temp, first, second)
        source, strict = tools(temp, second, prior, new, unpacked)
        regression(source, new, strict)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    args = parser.parse_args()
    main(args.baseline.resolve(), args.candidate.resolve())
