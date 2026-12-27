"""Verify analyzer contracts on both runtimes and consume one exact package."""
import argparse
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
PROJECT = "src/Immutive.Immutability"
CONTRACT_GROUPS = [
    (15, 11), (5, 3), (2, 0), (3, 1), (8, 0), (2, 1), (1, 0),
    # Framework collections, nested arguments, shadow types, declarations, external references,
    # compilation isolation, depth and distinct-type limits.
    (32, 19), (9, 8), (1, 1), (12, 10), (12, 11), (1, 1), (4, 3), (14, 1),
    (2, 2), (6, 5), (1, 1),  # Expanding generics, aliased collections and a same-name substitute.
    (7, 5),  # Member paths, partial declarations and the documented repair.
]


def run(root, *cmd):
    proc = subprocess.run(cmd, cwd=root, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if proc.returncode:
        print(proc.stdout, flush=True)
        proc.check_returncode()
    return proc.stdout.strip()


def git(root, *cmd):
    return run(root, "git", *cmd)


def contracts(root, framework):
    log = run(root, "dotnet", "run", "--project", "tests/Contracts", "--no-restore",
              "-c", "Release", "-f", framework)
    return verify_output(log)


def verify_output(log):
    results = re.findall(r"^PASS ([0-9.]+) types=(\d+) diagnostics=(\d+)", log, re.M)
    if [(int(n), int(c)) for _, n, c in results] != CONTRACT_GROUPS:
        raise RuntimeError(log)
    return results[0][0]


def pack(root, folder):
    stamp = git(root, "log", "-1", "--pretty=%ct")
    run(root, "dotnet", "pack", PROJECT, "-c", "Release", "--no-restore", "-o", str(folder),
        "-p:DeterministicTimestamp=" + stamp)


def check(release_packages=None):
    run(ROOT, "dotnet", "restore", "tests/Contracts")
    for framework in ("net10.0", "net11.0"):
        print("PASS contracts", contracts(ROOT, framework), flush=True)
    if release_packages is not None and sys.platform == "linux":
        return  # Both consumers already verified this exact file in the Linux release job.
    with TemporaryDirectory() as directory:
        feed = release_packages or Path(directory) / "feed"
        if release_packages is None:
            pack(ROOT, feed)
        subprocess.run([sys.executable, "eng/verify_package.py", feed, git(ROOT, "rev-parse", "HEAD"),
                        Path(directory) / "quality.json"], cwd=ROOT, check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--release-packages", type=Path)
    check(parser.parse_args().release_packages)

    if sys.platform == "linux" and len(sys.argv)==1:
        program = ROOT / "tests/Contracts/Program.cs"
        needle = "    foreach(var d in diagnostics)"
        original = program.read_text()
        assert original.count(needle)==1
        try:
            program.write_text(original.replace(needle,r'''
    static string[] Keys(IEnumerable<Diagnostic> values) =>
        values.Select(x => $"{x.Id}|{x.Severity}|{x.Location.SourceTree?.FilePath}|{x.Location.SourceSpan}|{x.GetMessage()}").Order().ToArray();
    var reference = Keys(diagnostics);
    for (int round = -2; round < 16; round++)
    {
        double[] times = new double[2];
        long[] sizes = new long[2];
        for(int step = 0; step < 2; step++)
        {
            int mode = (round + step) & 1;
            var input = c.Clone();
            var before = GC.GetTotalAllocatedBytes(true);
            var tick = Stopwatch.GetTimestamp();
            ImmutableArray<Diagnostic> found;
            if (mode == 0)
            {
                if(input.GetDiagnostics().Any(x=>x.Severity==DiagnosticSeverity.Error)) throw new Exception("compiler");
                found = await input.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync();
            }
            else
            {
                var combined = await input.WithAnalyzers([analyzer]).GetAllDiagnosticsAsync();
                if(combined.Any(x=>x.Severity==DiagnosticSeverity.Error)) throw new Exception("compiler");
                found = combined.Where(x=>!x.Descriptor.CustomTags.Contains(WellKnownDiagnosticTags.Compiler)).ToImmutableArray();
            }
            times[mode] = Stopwatch.GetElapsedTime(tick).TotalMilliseconds;
            sizes[mode] = GC.GetTotalAllocatedBytes(true) - before;
            if(!Keys(found).SequenceEqual(reference)) throw new Exception("differential");
        }
        if(round>=0)Console.WriteLine($"BOTH,{round},{times[0]:F5},{times[1]:F5},{sizes[0]},{sizes[1]}");
    }
''' + needle))
            subprocess.run(["dotnet","run","--project","tests/Contracts","--no-restore","-c","Release","-f","net11.0"],cwd=ROOT,check=True)
        finally:
            program.write_text(original)
