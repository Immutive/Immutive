"""Feed verified unary long representatives from #647 to the released 1.8.0 CLI."""
import argparse
from hashlib import sha256
import os
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZipFile


ANALYSIS = "7314dbdf97d218f289ae14717517a39c6ff9c9e2034e6b046179fa31c2bfc3ba:docs/experiments/program-semantics"
MODELS = ("36614a70c9ca0e0238ad51bc8ab241a1ee4e396e5dc70493027ff9d81045d516:"
          "products/StructuralView/tests/InvariantsContracts/finite.py")
PACKAGE_HASH = "6355cc43fc3529b69368b3d54ccbb8d0f2deb7ae137d69c9402daf2ef7b8fc10"


def build(root, package):
    if sha256(package.read_bytes()).hexdigest() != PACKAGE_HASH:
        raise ValueError("Supply the published Immutive.Invariants.1.8.0.nupkg")
    for path in subprocess.check_output(
            ["git", "ls-tree", "-r", "--name-only", ANALYSIS, "src", "checks/Checks.csproj"], text=True).splitlines():
        (root / path).parent.mkdir(exist_ok=True)
        (root / path).write_bytes(subprocess.check_output(["git", "show", f"{ANALYSIS}/{path}"]))
    model_text = subprocess.check_output(["git", "show", MODELS], text=True)
    quote, more = re.findall(r'^(?:QUOTE = |MODELS = QUOTE \+ )"""(.*?)"""', model_text, re.M | re.S)
    (root / "checks/Models.cs").write_text(
        "using Immutive.Invariants;\nusing System.ComponentModel.DataAnnotations;\n" + quote + more, encoding="utf-8")
    shutil.copyfile(Path(__file__).with_name("Probe.cs"), root / "checks/Program.cs")
    feed = root / "feed"
    feed.mkdir()
    shutil.copyfile(package, feed / "Immutive.Invariants.1.8.0.nupkg")
    with ZipFile(package) as z:
        (root / "CompareInvariants.cs").write_bytes(z.read("tools/CompareInvariants.cs.txt"))
    project = root / "checks/Checks.csproj"
    ref = '<PackageReference Include="Immutive.Invariants" Version="[1.8.0]" />'
    project.write_text(project.read_text().replace("</ItemGroup>", ref + "</ItemGroup>"))
    (root / "global.json").write_text('{"sdk":{"version":"10.0.405"}}')
    env = dict(os.environ, NUGET_PACKAGES=str(root / "cache"), NuGetAudit="false")
    for target, output in [(project, "app"), ("CompareInvariants.cs", "tool")]:
        subprocess.run(["dotnet", "build", target, "-o", output, "-c", "Release", "--source", feed, "-v:q"],
                       env=env, cwd=root, check=True, timeout=180)
    return root / "app/Checks.dll", root / "tool/CompareInvariants.dll"


def run(root, package, solver):
    dll, tool = build(root, package)
    result = subprocess.run(["dotnet", dll], text=True, cwd=root, stdout=subprocess.PIPE, timeout=60)
    print(result.stdout)
    result.check_returncode()
    grids = dict(re.findall(r"^GRID (\w+) (.+)$", result.stdout, re.M))
    options = [()]
    if solver:
        options.append(("--z3", solver.resolve(strict=True)))
    for mode in options:
        def check(name, inputs, code, *expected):
            cmd = ["dotnet", tool, "--solve", dll, name, "--finite", "--minimum", *inputs.split(), *mode]
            r = subprocess.run(cmd, cwd=root, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=90)
            text = r.stdout
            if (r.returncode != code or any(t not in text for t in expected) or
                    (code == 2 and re.search(r"^(Witness:|Conflict:)", text, re.M))):
                raise AssertionError((cmd, text))
            print(name, code, ", ".join(expected))

        full = "OrderId=-9223372036854775808..9223372036854775807"
        scope = " UnitPrice=500.005..500.008 Quantity=0..1 Method=Invoice Approved=false"
        check("Quote", full + scope, 2, "Domain exceeds")
        check("Quote", grids["Quote"] + scope, 0, "Witness:", "UnitPrice=500.005", "Quantity=1")
        check("Quote", grids["Quote"] + scope.replace(".005", ".006"), 1,
              "Conflict: Range(Quantity), Credit", "Without Credit:", "Without Range(Quantity):")
        check("Meter", grids["Meter"] + " Step=1.0,1.00", 0, "Witness:", "Step=1.00")
        check("Rejected", grids["Rejected"], 1, "Conflict: Never", "Without Never:")
        # Negative control only: borrowing another model's grid would lose the one accepted ID.
        check("Shared", grids["Quote"], 1, "Conflict: Selected")
        check("Shared", "OrderId=4000000001", 0, "Witness: OrderId=4000000001")
        check("Risky", "OrderId=9223372036854775807", 2, "Rule Next threw OverflowException")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--z3", type=Path)
    args = parser.parse_args()
    with TemporaryDirectory() as tmp:
        run(Path(tmp), args.package, args.z3)
