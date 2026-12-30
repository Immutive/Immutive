"""Build public tools and, optionally, two local held-out judges. No persistent cache."""
from pathlib import Path
import os
import shutil
import json
import subprocess as sp
import sys
import tempfile
from time import perf_counter

sdk = Path(os.environ["DOTNET_ROOT"])
refs = sdk / "packs/Microsoft.NETCore.App.Ref/10.0.16/ref/net10.0"
args = ["dotnet", sdk / "sdk/11.0.101/Roslyn/bincore/csc.dll", "-nologo", "-nostdlib",
        "-target:exe", "-langversion:14", "-nullable:enable", "-optimize+", "-warnaserror+",
        *["-r:"+str(p) for p in sorted(refs.glob("*.dll"))]]
source = "products/StructuralView/src/Immutive.Invariants/tools/CompareInvariants.cs"
versions = ["5461db1a782751b521e95765cccc3272d4311bea66dcda2729a7d8d63b950a19", "273a3e16d6e44d4cb16ee3efcb913a13af712745a20634f7ded1dc16ae28d569"]
config = {"runtimeOptions": {"tfm": "net10.0", "framework": {"name": "Microsoft.NETCore.App", "version": "10.0.16"}}}
usings = "".join("global using " + n + ";\n" for n in [
    "System", "System.IO", "System.Collections.Generic", "System.Linq", "System.Threading", "System.Threading.Tasks"])


def build(root, files, flags):
    root.mkdir(exist_ok=True, parents=True)
    dll = root / "Check.dll"
    (root / "Check.runtimeconfig.json").write_text(json.dumps(config))
    start = perf_counter()
    sp.run([*args, "-out:"+str(dll), *flags, *files], check=True, cwd=root)
    return dll.read_bytes(), round(perf_counter()-start, 3)


def controls(work):
    current, old = [sp.check_output(["git", "show", ref+":"+source]).split(b"\n", 1)[1] for ref in reversed(versions)]

    def run(directory, mode, code=current, probe=False):
        directory.mkdir(exist_ok=True)
        (directory / "Check.cs").write_bytes(code)
        (directory / "Usings.cs").write_text(usings)
        flags = {"raw": [], "fixed": ["-deterministic+"], "debug": ["-deterministic+", "-debug:embedded"],
                 "mapped": ["-deterministic+", "-debug:embedded", "-pathmap:"+str(directory)+"=/src"]}[mode]
        data, seconds = build(directory, ["Usings.cs", "Check.cs"], flags)
        out = sp.check_output(["dotnet", "Check.dll", "--help"], cwd=directory)
        if not out or (not probe and b"CompareInvariants" not in out):
            raise ValueError("Missing output")
        return data, out, seconds

    a, b = work / "a", work / "b"
    pairs = []
    for mode in ("raw", "fixed", "debug", "mapped"):
        pairs.append((mode, run(a, mode), run(a if mode == "raw" else b, mode)))
    pairs.append(("differentSource", run(a, "fixed"), run(a, "fixed", old)))
    location = b'using System.Runtime.CompilerServices;\nstatic string Site([CallerFilePath] string path = "") => path;\nConsole.WriteLine(Site());\n'
    plain = run(a, "debug", location, True)
    mapped = run(a, "mapped", location, True)
    pairs.append(("callerPath", plain, mapped))
    pairs.append(("twoMappedRoots", mapped, run(b, "mapped", location, True)))
    for name, x, y in pairs:
        print(name, "same_bytes", x[0] == y[0], "same_output", x[1] == y[1], "build_s", x[2], y[2], flush=True)


def judges(work, private):
    for t in ("O", "F"):
        root = private / "grade"
        src = [private / "pack/Usings.cs", root / (t+".cs"), root / "Entry.cs", root / "Fault.cs"]
        reference = "-r:"+str(private / "binaries" / t / "Candidate.dll")
        for label, flags in [("raw", []), ("fixed", ["-deterministic+"])]:
            first, u = build(work / t, src, [reference, *flags])
            second, v = build(work / t, src, [reference, *flags])
            print(t, label, "same_bytes", first == second, "build_s", u, v, flush=True)
            if label == "fixed" and first != second:
                raise ValueError("Unstable judge")
        if t == "F":
            revised, _ = build(work / "previous", [src[0], root / "F.v1", *src[2:]], [reference, "-deterministic+"])
            print("changedExpectation", "same_bytes", revised == first)
            if revised == first:
                raise ValueError("Missing change")
        # All candidate files remain untouched. Only the grader is replaced.
        count = 0
        for name, (task, group, rep) in json.loads((private / "plan.json").read_text()).items():
            if t != task:
                continue
            for stage in ["initial", "changed", "broken", "repair"]:
                src = private / "replay/fresh" / name / stage
                dest = work / name / stage
                dest.mkdir(parents=True)
                for file in src.iterdir():
                    if file.name not in {"metrics.json", "Judge.dll"}:
                        shutil.copyfile(file, dest / file.name)
                (dest / "Judge.dll").write_bytes(first)
                mode = "initial" if stage == "initial" else "changed"
                full = sp.check_output(["dotnet", dest / "Judge.dll", mode, stage], timeout=30)
                if json.loads(full) != json.loads((src / "metrics.json").read_text())[0]:
                    raise ValueError("Different result")
                count += 1
        if count != 80:
            raise ValueError("Incomplete")
        print(t, "all_results_match", count, flush=True)


with tempfile.TemporaryDirectory() as folder:
    controls(Path(folder))
    if len(sys.argv) == 2:
        judges(Path(folder), Path(sys.argv[1]).resolve())
