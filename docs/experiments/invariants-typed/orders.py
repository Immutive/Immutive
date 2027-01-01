"""Compare a typed proposal with the real order ledger and generated factory.

Run from the repository root with a trusted, built CompareInvariants.dll:
python3 docs/experiments/invariants-typed/orders.py path/to/CompareInvariants.dll [--z3 /path/to/z3]
Use --baseline with the 1.7.0 tool instead to verify the former limitation.
"""
import argparse
from itertools import combinations
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory


def build(work):
    # Replace the web entry point only for this isolated build. Keep all project references.
    shutil.copyfile(Path(__file__).with_name("Order.cs"), work / "Order.cs")
    targets = work / "Experiment.targets"
    targets.write_text("""<Project>
  <ItemGroup Condition="'$(MSBuildProjectName)' == 'BusinessDataManagement'">
    <Compile Remove="Program.cs" />
    <Compile Include="$(MSBuildThisFileDirectory)Order.cs" />
  </ItemGroup>
</Project>
""", encoding="utf-8")
    app = "BusinessDataManagement"
    project = Path("examples") / app / f"{app}.csproj"
    subprocess.run(["dotnet", "build", project, "-c", "Release", "-m:1", "-v:q",
                    "--artifacts-path", work, "-p:NuGetAudit=false",
                    f"-p:CustomAfterMicrosoftCommonTargets={targets}"], check=True)
    return work / "bin" / app / "release" / f"{app}.dll"


def ledger(dll, work):
    rows = {}
    for line in subprocess.check_output(["dotnet", dll], cwd=work, text=True).splitlines():
        point, errors = line.split("|")
        rows[point] = set(errors.split(";")) if errors else set()
    if len(rows) != 96 or sum(not failures for failures in rows.values()) != 13:
        raise AssertionError("Unexpected exhaustive results")
    print("96 combinations, 16 fit the ledger, 13 also meet the quote policy")
    return rows

def check(cmd, rows, baseline):
    result = subprocess.run(cmd, text=True, capture_output=True, timeout=90)
    out = result.stdout + result.stderr
    print(" ".join(cmd[5:]), out, sep="\n")
    witnesses = re.findall(r"^Witness: (.+)$", out, re.M)
    conflicts = re.findall(r"^Conflict: (.+)$", out, re.M)
    without = re.findall(r"^Without (.+?): (.+)$", out, re.M)
    if baseline:
        if (result.returncode != 2 or witnesses or conflicts or without or
                "--solve requires at most 64 int inputs." not in out):
            raise AssertionError(out)
        return
    if any(not failures for failures in rows.values()):
        if (result.returncode != 0 or conflicts or without or len(witnesses) != 1 or
                rows.get(witnesses[0]) != set()):
            raise AssertionError(out)
        return
    if result.returncode != 1 or witnesses or len(conflicts) != 1 or "Minimum cardinality" not in out:
        raise AssertionError(out)
    # Every row must fail at least one retained rule. Enumerate every smaller subset independently.
    core = set(conflicts[0].split(", "))
    rules = set.union(*rows.values())

    def conflict(subset):
        return all(failures.intersection(subset) for failures in rows.values())

    if not conflict(core) or any(conflict(subset) for k in range(len(core)) for subset in combinations(rules, k)):
        raise AssertionError(out)
    if len(without) != len(core) or set(dict(without)) != core:
        raise AssertionError(out)
    for removed, point in without:
        if point not in rows or rows[point] & core != {removed}:
            raise AssertionError(out)


def run(args):
    with TemporaryDirectory() as temp:
        work = Path(temp)
        dll = build(work)
        all_rows = ledger(dll, work)
        cmd = ["dotnet", args.tool, "--solve", dll, "BusinessDataManagement.Quote"]
        if not args.baseline:
            cmd += ["--finite", "--minimum"]
            if args.z3:
                cmd += ["--z3", args.z3]
        check([*cmd, "OrderId=4000000000..4000000001", "PreviousId=4000000000", "Free=0", "Held=1",
               "Quantity=0..2", "Price=500.005..500.008", "Terms=Prepaid,Invoice", "Approved=false,true"],
              all_rows, args.baseline)
        for new, high, terms, approved, count in [
            (False, False, "Invoice", "false", 1),  # only the halfway price and original order fit
            (False, True, "Invoice", "false", 0),   # minimum quantity conflicts with credit
            (True, False, "Prepaid", "false", 0),   # a new order cannot reclaim the previous reservation
            (False, True, "Invoice", "true", 3),
            (False, False, "Prepaid", "false", 4),
        ]:
            ids = "4000000001" if new else "4000000000..4000000001"
            prices = "500.006..500.008" if high else "500.005..500.008"
            axes = [f"OrderId={ids}", "PreviousId=4000000000", "Free=0", "Held=1", "Quantity=0..2",
                    f"Price={prices}", f"Terms={terms}", f"Approved={approved}"]
            rows = {point: failures for point, failures in all_rows.items()
                    if (not new or point.startswith("OrderId=4000000001,")) and
                    (not high or "Price=500.005," not in point) and
                    point.endswith(f"Terms={terms}, Approved={approved}")}
            if sum(not failures for failures in rows.values()) != count:
                raise AssertionError(axes)
            check([*cmd, *axes], rows, args.baseline)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tool", type=Path)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--baseline", action="store_true")
    mode.add_argument("--z3")
    run(parser.parse_args())
