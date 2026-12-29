"""Compare changes to the contracts of two existing apps in disposable builds."""

import argparse
import hashlib
from pathlib import Path
import shutil
import subprocess
import tempfile

CONFIG = "ConfigurationEditor"
ORDERS = "BusinessDataManagement"
TOOL = "products/StructuralView/src/Immutive.Invariants/tools/CompareInvariants.cs"
TFM = "net10.0"


def prepare(repo, root):
    ignore = shutil.ignore_patterns("bin", "obj", "Browser", "*.db", "tools")
    for name in ("StructuralView", "Immutability", "ValueCollections"):
        folder = Path("products") / name
        shutil.copytree(repo / folder / "src", root / folder / "src", ignore=ignore)
        for item in (repo / folder).glob("Directory.Build.*"):
            shutil.copyfile(item, root / folder / item.name)
    for app in (CONFIG, ORDERS):
        folder = Path("examples") / app
        shutil.copytree(repo / folder, root / folder, ignore=ignore)
    for name in ("design/tokens.css", "design/immutive.png", "examples/app.css", "examples/app.js", TOOL):
        (root / name).parent.mkdir(exist_ok=True)
        shutil.copyfile(repo / name, root / name)


def run(cwd, *args, status=0):
    p = subprocess.run(["dotnet", *args], cwd=cwd, stdout=subprocess.PIPE,
                       stderr=subprocess.STDOUT, encoding="utf-8", timeout=240)
    if p.returncode != status:
        raise RuntimeError(f"{args} in {cwd} returned {p.returncode}, expected {status}\n{p.stdout}")
    return p.stdout.strip()


def build(folder, *options):
    run(folder, "build", "-c", "Release", "-m:1", "-v:q", "--disable-build-servers", *options)
    return folder / "bin" / "Release" / TFM


def instrument(folder, app):
    # No changes to the checks or correctness oracle. Catch only their assertion failures.
    prefix = "#define CONFIG\n" if app == CONFIG else ""
    (folder / "Probe.cs").write_text(prefix + Path(__file__).with_name("Probe.cs").read_text())
    path = folder / "Program.cs"
    check = 'if (args is ["--check"]) { await Checks.Run(); return; }'
    hook = """
if (args is ["--probe"]) { Probe.Run(); return; }
try
{
    if (args is ["--verify"]) { Probe.Compare(); return; }
    if (args is ["--check"]) { await Checks.Run(); return; }
}
catch (Exception e) when (e.GetBaseException() is InvalidOperationException)
{
    Console.WriteLine("Assertion: " + e.GetBaseException().Message);
    Environment.ExitCode = 3;
    return;
}
"""
    path.write_text(replace_once(path.read_text(), check, hook))


def replace_once(text, old, new):
    if text.count(old) != 1:
        raise RuntimeError(f"Expected exactly one occurrence of {old!r}")
    return text.replace(old, new)


def variants(app):
    if app == CONFIG:
        yield "strict", "minimum <= capacity;", "minimum < capacity;"
        yield "diagnostic", "allocated <= capacity;", "allocated > 64 || allocated <= capacity;"
        yield "interior", "minimum <= capacity;", "minimum <= capacity && !(minimum == 17 && capacity == 17);"
        yield "sum", "minimum <= capacity;", "minimum <= capacity && !(minimum == capacity && (long)minimum + capacity == 34);"
        yield "fixed", "allocated <= capacity;", "capacity >= allocated;"
    else:
        yield "strict", "reserved + quantity <= onHand;", "reserved + quantity < onHand;"
        yield "diagnostic", "Range(0, 100)] public int Reserved", "Range(0, 99)] public int Reserved"
        yield "fixed", "reserved + quantity <= onHand;", "onHand >= reserved + quantity;"


def compile_versions(root, app):
    folder = root / "examples" / app
    instrument(folder, app)
    path = folder / "Model.cs"
    baseline = path.read_text()
    for label, old, new in [("before", None, None), *variants(app)]:
        if old:
            path.write_text(replace_once(baseline, old, new))
        options = ("--no-restore", "-p:BuildProjectReferences=false") if old else ()
        out = build(folder, *options)
        snapshot = root / app / label
        shutil.copytree(out, snapshot)


def recheck(root, app, label, folder):
    # Compile the generated .cs once. Keep the consumer fixed and swap only the model assembly.
    (folder / "Regression.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>{TFM}</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="{app}" HintPath="../../before/{app}.dll" />
    <Reference Include="Immutive.Invariants" HintPath="../../before/Immutive.Invariants.dll" />
  </ItemGroup>
</Project>
""")
    (folder / "Program.cs").write_text("""
try { InvariantRegression.Run(); }
catch (System.InvalidOperationException e)
{
    System.Console.WriteLine(e.Message);
    return 3;
}
return 0;
""")
    out = build(folder)
    for version in ("before", label, "fixed"):
        file = app + ".dll"
        shutil.copyfile(root / app / version / file, out / file)
        output = run(out, "Regression.dll", status=3 if version == label else 0)
        if version == label and "Invariant changed" not in output:
            raise RuntimeError(output)
        print("  regression", version, output or "pass")


def compile_tool(root, version, source):
    folder = root / version
    folder.mkdir()
    target = folder / "CompareInvariants.cs"
    shutil.copyfile(source, target)
    print(version, "SHA256", hashlib.sha256(target.read_bytes()).hexdigest())
    run(folder, "build", target, "--disable-build-servers", "-v:q", "-c", "Release", "-o", "out")
    return folder / "out" / "CompareInvariants.dll"


def evaluate(root, app, tools):
    model = "Budget" if app == CONFIG else "Allocation"
    assembly = app + ".dll"
    before = root / app / "before" / assembly
    for label in ["before", *(v[0] for v in variants(app))]:
        print(f"\n{app}.{model} {label}", flush=True)
        folder = root / app / label
        for flag in ("--check", "--verify"):
            rejected = label == "strict"
            line = run(folder, assembly, flag, status=3 if rejected else 0)
            if rejected:
                reasons = (("Expected errors only on", "Acceptance case 248") if app == CONFIG
                           else ("Exclude the old order", "Stock boundaries"))
                if reasons[flag == "--verify"] not in line:
                    raise RuntimeError(line)
            print(flag, line)
        probe = run(folder, assembly, "--probe")
        print(probe)
        if label in ("before", "fixed") and "gained=0 lost=0 diagnosticsOnly=0" not in probe:
            raise RuntimeError("Control disagrees with the independent oracle")
        for version, tool in tools.items():
            detects = label in ("strict", "diagnostic") or (label == "interior" and version == "current")
            runner = root / app / version / label
            runner.mkdir(parents=True)
            output = runner / "InvariantRegression.cs"
            result = run(root, tool, before, folder / assembly, f"{app}.{model}",
                         "--test", output, status=int(detects))
            if output.exists() != detects:
                raise RuntimeError(result)
            for line in result.splitlines():
                if line.startswith("Sampled "):
                    print(version, line)
                elif version == "current" and not line.startswith("Created "):
                    print(line)
            if detects and version == "current":
                recheck(root, app, label, runner)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("repository", type=Path, help="Trusted Immutive checkout with CompareInvariants.cs")
    args = parser.parse_args()
    initial = Path(__file__).resolve().parents[1] / "initial" / "CompareInvariants.cs"
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        prepare(args.repository.resolve(), root)
        print("dotnet", run(root, "--version"))
        tools = {"initial": compile_tool(root, "initial", initial),
                 "current": compile_tool(root, "current", root / TOOL)}
        for app in (CONFIG, ORDERS):
            compile_versions(root, app)
            evaluate(root, app, tools)


if __name__ == "__main__":
    main()
