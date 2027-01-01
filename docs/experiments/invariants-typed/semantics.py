"""Probe #626 at #637 using a real 1.7.0 package. Run from the repo root.
python3 docs/experiments/invariants-typed/semantics.py path/to/Immutive.Invariants.1.7.0.nupkg
"""
from hashlib import sha256
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory


REF = "de1f694faad32c73669667a57ea6d72015a23aee8c002a4d6945e26f5294d4b6"
TREE = REF + ":docs/experiments/program-semantics"
SHA = "3be884d87c6a48544073b27fe2db880f39cd3d50412a3cbc504638973b495e0a"
ORDER = """
using Immutive.Invariants;

public enum Payment { Cash, Invoice }

[GenerateInvariantFactory]
public sealed partial class Order
{
    public long Quantity { get; }
    public decimal Price { get; }
    public Payment Way { get; }
    public bool Approved { get; }

    [Invariant(nameof(Quantity))]
    private static bool Positive(long n) => n > 0L;

    [Invariant(nameof(Quantity), nameof(Price))]
    private static bool Limit(long n, decimal p) => n * p <= 30_000_000.00m;

    [Invariant(nameof(Way), nameof(Approved))]
    private static bool Terms(Payment w, bool a)
    {
        if (w == Payment.Invoice) return a;
        return w == Payment.Cash;
    }

    public static long Remainder(long requested, long available) =>
        requested > available ? 0L : available - requested;
}
"""
CHECK = """
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Reflection;

var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
    .Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
var source = CSharpCompilation.Create("Example",
    [CSharpSyntaxTree.ParseText(File.ReadAllText("checks/Order.cs"))], refs,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
foreach (var d in source.GetDiagnostics())
    if (d.Severity == DiagnosticSeverity.Error) throw new Exception(d.ToString());

var image = File.ReadAllBytes(Assembly.GetExecutingAssembly().Location);
foreach (var (kind, session, reason) in new[] {
    ("source", new AnalysisSession(source), "unsupported method"),
    ("IL", new AnalysisSession(implementation: image), "expected word return") })
{
    foreach (var rule in new[] { "Positive", "Limit", "Terms" })
    {
        var summary = session.AnalyzeWords("Order." + rule);
        Console.WriteLine($"{kind} {summary.Reason}");
        if (summary.Complete || summary.Reason?.EndsWith(reason, StringComparison.Ordinal) != true)
            throw new Exception($"Unexpected {kind} result for {rule}");
    }
    var control = session.AnalyzeWords("Order.Remainder");
    if (!control.Complete || control.Evaluate<long>([12, 15]).ReturnValue != 3 ||
        control.Evaluate<long>([16, 15]).ReturnValue != 0)
        throw new Exception($"Unexpected {kind} control result {control.Reason}");
    Console.WriteLine($"{kind} Remainder(12,15) = 3, Remainder(16,15) = 0");
}

foreach (var (price, approved, codes) in new[] {
    (0.01m, true, ""), (0.01m, false, "Terms"), (0.02m, true, "Limit"), (0.02m, false, "Limit,Terms") })
{
    var ok = Order.TryCreate(3_000_000_000L, price, Payment.Invoice, approved, out var order, out var violations);
    if (ok != (codes == "") || ok != (order != null) || string.Join(",", violations.Select(v => v.Code)) != codes)
        throw new Exception("Unexpected order decision");
    Console.WriteLine($"Invoice, {price}, approved={approved}, accepted={ok}, codes=[{codes}]");
}
"""


def run(package):
    if sha256(package.read_bytes()).hexdigest() != SHA:
        raise ValueError("Use the published Immutive.Invariants.1.7.0.nupkg")
    with TemporaryDirectory() as folder:
        work = Path(folder)
        (work / "global.json").write_text('{"sdk":{"version":"10.0.405"}}', encoding="utf-8")
        (work / "feed").mkdir()
        shutil.copyfile(package, work / "feed/Immutive.Invariants.1.7.0.nupkg")
        # Use the experiment's own project and SDK Roslyn references at the tested revision.
        for file in subprocess.check_output(
                ["git", "ls-tree", "-r", "--name-only", TREE, "src", "checks/Checks.csproj"], text=True).splitlines():
            dest = work / file
            dest.parent.mkdir(exist_ok=True)
            dest.write_bytes(subprocess.check_output(["git", "show", f"{TREE}/{file}"]))
        project = work / "checks/Checks.csproj"
        dep = '<PackageReference Include="Immutive.Invariants" Version="[1.7.0]" />'
        project.write_text(project.read_text(encoding="utf-8").replace("</ItemGroup>", dep + "</ItemGroup>"),
                           encoding="utf-8")
        (work / "checks/Order.cs").write_text(ORDER, encoding="utf-8")
        (work / "checks/Program.cs").write_text(CHECK, encoding="utf-8")
        env = dict(os.environ, NUGET_PACKAGES=str(work / "packages"), NuGetAudit="false")
        subprocess.run(["dotnet", "restore", project, "--source", work / "feed"], cwd=work, env=env, check=True)
        subprocess.run(["dotnet", "run", "--no-restore", "-c", "Release", "--project", project],
                       cwd=work, env=env, check=True)


if __name__ == "__main__":
    run(Path(sys.argv[1]))
