"""Count real keyed lookups in six fresh processes. Discard all instrumented timings.

Run as observe.py PACKAGE --root PRODUCT_CHECKOUT. Counts cover the entire check or
driver, including setup, warm-up and checksum checks. Slots are cumulative, not live.
Indexed lookups include the build-triggering lookup and proven absences. Reuses
exclude the build-triggering lookup. Positions count successful original-row matches.
"""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile

import run


def replace(path, anchor, replacement):
    source = path.read_text(encoding="utf-8")
    if source.count(anchor) != 1:
        raise ValueError(f"Review probe for {path.name}: {anchor!r}")
    path.write_text(source.replace(anchor, replacement), encoding="utf-8")


def prepare(tmp):
    editing = tmp / "products/StructuralView/src/StructuralView.Editing"
    rows = editing / "EditRows.cs"
    index = editing / "OriginalKeyIndex.cs"
    (editing / "RowProbe.cs").write_text("""
namespace Immutive.StructuralView.Editing;

/// <summary>Process totals across all closed generic types.</summary>
public static class RowProbe
{
    internal static long Keyed, Scans, Dictionary, Builds, Slots, Indexed, Reuses, Positions;

    /// <summary>Only called after the application checks or workload return normally.</summary>
    public static void Report(string kind) =>
        Console.WriteLine($"observed {AppDomain.CurrentDomain.FriendlyName} {kind} keyed={Keyed} scans={Scans} dictionary={Dictionary} builds={Builds} slots={Slots} indexed={Indexed} reuses={Reuses} positions={Positions}");
}
""", encoding="utf-8")
    replace(index, "private volatile int[]? positions;", """private volatile int[]? positions;
    internal bool Ready => positions is { Length: > 0 };""")
    replace(index, "return map;", """Interlocked.Increment(ref RowProbe.Builds);
        Interlocked.Add(ref RowProbe.Slots, map.Length);
        return map;""")
    replace(rows, "int? match = null;", """int? match = null;
            Interlocked.Increment(ref RowProbe.Keyed);""")
    lookup = "bool resolved = index != null && index.TryLookup((int)(object)value, out match);"
    replace(rows, lookup, "bool ready = index?.Ready == true;\n            " + lookup + """
            if (resolved)
            {
                Interlocked.Increment(ref RowProbe.Indexed);
                if (ready) Interlocked.Increment(ref RowProbe.Reuses);
                if (match.HasValue) Interlocked.Increment(ref RowProbe.Positions);
            }""")
    for counter, anchor in (("Scans", "for (var i = 0; i < original.Count; i++) Match(i, original[i]);"),
                            ("Dictionary", "if (indexByKey is null)")):
        replace(rows, anchor, f"Interlocked.Increment(ref RowProbe.{counter});\n                {anchor}")

    # Do not use process-exit callbacks or finally blocks that could mask a failed check.
    probe = "global::Immutive.StructuralView.Editing.RowProbe.Report"
    for directory, _, driver, checks, _ in run.CASES:
        program = tmp / "examples" / directory / "Program.cs"
        end = "await Checks.Run();" if checks else "RateCardExample.RateCardCheck.Run();"
        replace(program, end, end + f' {probe}("check");')
        shutil.copyfile(run.HERE / (driver + ".cs"), tmp / (driver + ".cs"))
    measure = tmp / "Measure.cs"
    shutil.copyfile(run.HERE / measure.name, measure)
    replace(measure, "Main() => Workload.Run();", 'Main() { Workload.Run(); ' + probe + '("driver"); }')
    return tmp


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("package", type=Path)
    cli.add_argument("--root", type=Path, required=True)
    cli.set_defaults(modes=["auto"], stage=True, late=False)
    with tempfile.TemporaryDirectory() as temp:
        folder = Path(temp)
        run.compare(cli.parse_args(), folder, prepare)
        for directory, project, *_ in run.CASES:
            cwd = folder / "auto" / directory
            dll = cwd / f"bin/Release/net10.0/{project}.dll"
            process = subprocess.run(["dotnet", dll], cwd=cwd, check=True, text=True,
                                     stdout=subprocess.PIPE, timeout=120)
            report, = (line for line in process.stdout.splitlines() if line.startswith("observed "))
            print(report, flush=True)
