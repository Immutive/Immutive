"""Compare unmodified C# under plain, adaptive and unconditional builds in a clean directory."""
import argparse
import csv
import hashlib
import statistics
import os
from pathlib import Path
import shutil
import subprocess
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parent
cli = argparse.ArgumentParser(description=__doc__)
cli.add_argument("--feed", type=Path, help="folder containing the local alpha.2 package")
source = cli.add_mutually_exclusive_group(required=True)
source.add_argument("--qc-feed", type=Path, help="offline QuantConnect.Common + transitive packages")
source.add_argument("--online", action="store_true", help="restore QuantConnect dependencies from nuget.org")
cli.add_argument("--out", type=Path, required=True, help="new directory outside this repo")
cli.add_argument("--blocks", type=int, choices=(1, 3), default=1, help="rotate execution order across independent processes")
cli.add_argument("--plain-only", action="store_true")
cli.add_argument("--check", action="store_true", help="short correctness run only")
cli.add_argument("--diagnostics", action=argparse.BooleanOptionalAction, default=True,
                 help="verify the five runtime sites in separate processes after measuring")
opt = cli.parse_args()
if not opt.plain_only and not opt.feed:
    cli.error("--feed is required for the optimizer")
work = opt.out.resolve()
work.mkdir(parents=True)
env = dict(os.environ, NUGET_PACKAGES=str(work / "packages"),
           DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
for key in ("IMMUTIVE_OPTIMIZE_MODE", "IMMUTIVE_OPTIMIZE_REPORT"):
    env.pop(key, None)

# Never ask nuget.org for the local package. No inherited sources or shared packages.
config = ET.fromstring("<configuration><packageSources><clear/></packageSources>"
                       "<packageSourceMapping><clear/></packageSourceMapping></configuration>")


def feed(name, path, pattern):
    ET.SubElement(config.find("packageSources"), "add", key=name, value=str(path))
    item = ET.SubElement(config.find("packageSourceMapping"), "packageSource", key=name)
    ET.SubElement(item, "package", pattern=pattern)


feed("qc", "https://api.nuget.org/v3/index.json" if opt.online else opt.qc_feed.resolve(), "*")
if opt.feed:
    feed("alpha", opt.feed.resolve(), "Immutive.Optimize")
ET.ElementTree(config).write(work / "NuGet.Config", encoding="utf-8")


def build(name):
    folder = work / name
    for project in ["Consumer", "Billing"]:
        shutil.copytree(root / project, folder / project, ignore=shutil.ignore_patterns("bin", "obj"))
    app = folder / "Consumer"
    project = app / "Trial.csproj"
    if name == "plain":
        project.write_text("".join(x for x in project.read_text().splitlines(True) if "Immutive.Optimize" not in x))
    subprocess.run(["dotnet", "restore", "--configfile", str(work / "NuGet.Config"),
                    "-p:NuGetAudit=false"], cwd=app, env=env, check=True)
    subprocess.run(["dotnet", "build", "-c", "Release", "--no-restore", "-p:EmitCompilerGeneratedFiles=true"],
                   cwd=app, env=env, check=True)
    output = app / "bin/Release/net10.0"
    digest = hashlib.sha256((output / "QuantConnect.Common.dll").read_bytes()).hexdigest()
    if digest != "b3d790ed8931cb37e1f7748b36684670c14524476ad908f7e8041e538cffc71d":
        raise RuntimeError(f"unexpected QuantConnect.Common.dll {digest}")
    size = sum(x.stat().st_size for x in (app / "obj/Release/net10.0/generated").rglob("*.cs"))
    print(f"{name} generated={size} B, Trial.dll={(output / 'Trial.dll').stat().st_size} B, QC={digest}", flush=True)
    return output / "Trial.dll"


def verify_report(report):
    expected = ["source:Statement.Amount", "source:Statement.FirstLine", "reference:Billing.Invoice.Total",
                "reference:QuantConnect.Parse.Decimal", "reference:QuantConnect.Parse.Double"]
    seen = []
    for line in report.splitlines():
        if not line.startswith("IMOPT "):
            continue
        _, label, *counters = line.split()
        fields = dict(x.split("=", 1) for x in counters if "=" in x)
        seen.append((label.partition("#")[0], int(fields.get("eligible", 0))))
    # List equality catches duplicate sites for the same method that would contaminate the control.
    if sorted(site for site, _ in seen) != sorted(expected) or any(n <= 0 for _, n in seen):
        raise RuntimeError(f"expected exactly five eligible sites {expected}, observed {seen}")


def run(dll, mode, block, diagnostic=False):
    options = dict(env, DOTNET_TieredCompilation="0")
    if diagnostic:
        options["IMMUTIVE_OPTIMIZE_REPORT"] = "1"
    if mode == "force":
        options["IMMUTIVE_OPTIMIZE_MODE"] = "force"
    command = ["dotnet", str(dll)] + (["--check"] if opt.check else [])
    result = subprocess.run(command, cwd=work, env=options, text=True, capture_output=True)
    if not diagnostic:
        (work / f"{mode}.{block}.csv").write_text(result.stdout)
    (work / f"{mode}.log").write_text(result.stderr)
    print(mode, result.stderr, flush=True)
    result.check_returncode()
    if diagnostic:
        verify_report(result.stderr)
    elif any(line.startswith("IMOPT ") for line in result.stderr.splitlines()):
        raise RuntimeError("unexpected optimizer report during measurement")
    return [line.rsplit(",", 1)[-1] for line in result.stdout.splitlines()]


plain = build("plain")
optimized = None if opt.plain_only else build("auto")
modes = ["plain", "adaptive", "force"] if optimized else ["plain"]
control = None
for block in range(opt.blocks):
    for mode in modes[block:] + modes[:block]:
        check = run(plain if mode == "plain" else optimized, mode, block)
        control = control or check
        if check != control:
            raise RuntimeError(f"{mode} differs from plain")
if optimized and opt.diagnostics:
    print("Separate diagnostic runs (discarding timings)", flush=True)
    for mode in modes[1:]:
        if run(optimized, mode, None, True) != control:
            raise RuntimeError(f"{mode} differs from plain")

# Keep individual runs for dispersion checks and summarize each cell across processes.
for mode in modes:
    blocks = [list(csv.DictReader((work / f"{mode}.{i}.csv").read_text().splitlines())) for i in range(opt.blocks)]
    with (work / f"{mode}.csv").open("w", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=blocks[0][0].keys(), lineterminator="\n")
        writer.writeheader()
        for cells in zip(*blocks, strict=True):
            row = dict(cells[0])
            row["n"] = sum(int(cell["n"]) for cell in cells)
            for field in ("first_ns", "median_ns", "median_bytes"):
                row[field] = statistics.median(float(cell[field]) for cell in cells)
            writer.writerow(row)
print("OK", work)
