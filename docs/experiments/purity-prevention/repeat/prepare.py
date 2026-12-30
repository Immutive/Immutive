"""Time complete repeated Roslyn analysis on the real projects with the policy enabled."""
import sys
from pathlib import Path

folder = Path(sys.argv[1])
program = folder / "Program.cs"
src = program.read_text()
src = src[:src.index('var controls =')] + '''var (previous, _) = LoadAnalyzer(["--package", Environment.GetEnvironmentVariable("PREVIOUS")!]);
Console.WriteLine(previous.GetType().Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
''' + src[src.index('foreach (var project in new[]'):]
src = src[:src.index("    await Measure(")] + '''    var label = Path.GetFileName(project);
    var input = Compile(label, trees, label == "StructuralView" ? [markers, JsonGenerator()] : [markers]);
    var errors = input.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length != 0) throw new InvalidOperationException("Bad input.");
    var identity = new Dictionary<string, string[]>();
    var process = System.Diagnostics.Process.GetCurrentProcess();
    for (int turn = 0; turn < 5; turn++)
    {
        foreach (var instance in turn == 1 || turn == 4 ? new[] { analyzer, previous } : new[] { previous, analyzer })
        {
            string arm = instance == analyzer ? "rc.3" : "rc.2";
            var allocated = GC.GetTotalAllocatedBytes(true);
            var cpu = process.TotalProcessorTime;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var driver = input.WithAnalyzers(ImmutableArray.Create(instance));
            var findings = await driver.GetAnalyzerDiagnosticsAsync();
            watch.Stop();
            cpu = process.TotalProcessorTime - cpu;
            allocated = GC.GetTotalAllocatedBytes(true) - allocated;
            if (findings.Any(d => d.Id is not ("PURE001" or "PURE002" or "PURE003")))
                throw new InvalidOperationException("Unexpected analyzer failure.");
            var actual = findings.Select(d => d.ToString()).OrderBy(t => t, StringComparer.Ordinal).ToArray();
            if (turn == 0) identity.Add(arm, actual);
            else if (!identity[arm].SequenceEqual(actual)) throw new InvalidOperationException("Findings changed.");
            Console.WriteLine(FormattableString.Invariant(
                $"TIME,{label},{turn},{arm},{watch.Elapsed.TotalMilliseconds:F3},{cpu.TotalMilliseconds:F3},{allocated},{findings.Length}"));
        }
    }
    process.Dispose();
}

''' + src[src.index("SyntaxTree Load("):]
src = src[:src.index("async Task Measure(")] + src[src.index("static (DiagnosticAnalyzer, ISourceGenerator) LoadAnalyzer"):]
src = src[:src.index("async Task CheckReview(")]
program.write_text(src)
