"""Observe only the three existing checks, in separate untimed processes without Optimize.

Usage: python3 -B observe.py PRODUCT_CHECKOUT TRUSTED_482_DRIVER_DIR NEW_STAGE
Counts are lookup paths entered, including requests for missing or duplicate keys.
initial counts first scans for a shared index. scans counts ordinary linear searches.
outside rejects an irregular key by range. linear counts arithmetic lookups, including misses.
builds and reuses split in-range, irregular lookups by whether they built a map.
"""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys


def replace(path, anchor, replacement):
    text = path.read_text(encoding="utf-8")
    if text.count(anchor) != 1:
        raise ValueError(f"Review probe for {path.name}: {anchor!r}")
    path.write_text(text.replace(anchor, replacement), encoding="utf-8")


def instrument(editing):
    rows = editing / "EditRows.cs"
    index = editing / "OriginalKeyIndex.cs"
    (editing / "RowProbe.cs").write_text("""
namespace Immutive.StructuralView.Editing;

/// <summary>Totals for all row types in one application process.</summary>
public static class RowProbe
{
    internal static long Keyed, Initial, Scans, Dictionary, Outside, Linear, Maps, Builds;

    /// <summary>Called only after the existing checks have completed.</summary>
    public static void Report()
    {
        if (Keyed != Initial + Scans + Dictionary + Outside + Linear + Maps || Builds > Maps)
            throw new InvalidOperationException("Unaccounted row lookup");
        Console.WriteLine($"observed {AppDomain.CurrentDomain.FriendlyName} check keyed={Keyed} " +
            $"initial={Initial} scans={Scans} dictionary={Dictionary} outside={Outside} " +
            $"linear={Linear} builds={Builds} reuses={Maps - Builds}");
    }
}
""", encoding="utf-8")
    for file, name, anchor in (
        (rows, "Keyed", "int? match = null;"),
        (rows, "Dictionary", "if (indexByKey is null)"),
        (index, "Initial", "this.source = source;"),
        (index, "Linear", "long position = offset / step;"),
        (index, "Maps", "var map = positions ??= Build();"),
        (index, "Builds", "return map;"),
    ):
        replace(file, anchor, f"Interlocked.Increment(ref RowProbe.{name}); {anchor}")
    scan = "for (var i = 0; i < original.Count; i++) Match(i, original[i]);"
    replace(rows, scan, "{ Interlocked.Increment(ref RowProbe.Scans); " + scan + " }")
    outside = "if (offset < 0 || offset >= width)"
    replace(index, outside + " return true;",
            outside + " { Interlocked.Increment(ref RowProbe.Outside); return true; }")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("source", "drivers", "stage"):
        parser.add_argument(arg, type=Path)
    args = parser.parse_args()
    sys.path.insert(0, str(args.drivers.resolve(strict=True)))
    from run import CASES

    stage = args.stage.resolve()
    stage.mkdir()
    for folder in ("design", "products", "examples"):
        shutil.copytree(args.source / folder, stage / folder,
                        ignore=shutil.ignore_patterns("obj", "bin", "artifacts"))
    instrument(stage / "products/StructuralView/src/StructuralView.Editing")
    for directory, project, _, checks, sites in CASES:
        cwd = stage / "examples" / directory
        end = "await Checks.Run();" if checks else "RateCardExample.RateCardCheck.Run();"
        replace(cwd / "Program.cs", end, end + " global::Immutive.StructuralView.Editing.RowProbe.Report();")
        subprocess.run(["dotnet", "build", project + ".csproj", "-m:1", "-c", "Release", "-v:q",
                        "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false",
                        "-p:EmitCompilerGeneratedFiles=true", "-p:UseSharedCompilation=false"],
                       cwd=cwd, check=True)
        assets = json.loads((cwd / "obj/project.assets.json").read_text())["libraries"]
        files = (cwd / "obj/Release/net10.0/generated").rglob("*.cs")
        selected = sum(f.read_text(encoding="utf-8-sig").count("scope.IndexedRows<") for f in files)
        if selected != sites or any(x.startswith("Immutive.Optimize/") for x in assets):
            raise ValueError(f"Unexpected configuration for {project}: {selected} selected tables")
        dll = cwd / f"bin/Release/net10.0/{project}.dll"
        result = subprocess.run(["dotnet", dll, *checks], cwd=cwd, check=True, text=True,
                                stdout=subprocess.PIPE, timeout=180)
        print(result.stdout, end="", flush=True)
        if sum(line.startswith("observed ") for line in result.stdout.splitlines()) != 1:
            raise ValueError(f"Missing or repeated probe report for {project}")


if __name__ == "__main__":
    main()
