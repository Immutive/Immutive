using System.Reflection;
using Immutive.ValueCollections;
using Immutive.ValueCollections.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using static Outcome;

if (args is ["allocations"])
{
    Console.WriteLine("type,count,immutableArrayBoxed_B,valueArrayCopy_B,valueArrayMove_B");
    Allocation.Run(3, Console.Out);
    Allocation.Run(1.5, Console.Out);
    return;
}

var tests = new List<(string Name, string Body, Outcome Expected, int Changed, string? Site)>();
const string start = "var a = new int[1]; var b = a; ";
const string move = "var v = ValueArray<int>.UnsafeMoveFrom(ref a); ";
void Case(string name, string after, Outcome expected, int changed = 0,
          string before = start, string transfer = move, string? site = null)
    => tests.Add((name, before + transfer + after + " return v[0];", expected, changed, site));

Case("fresh", "", Local, before: "var a = new int[1]; a[0] = 3;");
Case("last-use", "", Local, before: start + "b[0] = 5;");
Case("new-source", "a = new int[1]; a[0] = 4;", Local);
Case("empty-replacement", "_ = a.Length;", Local);
Case("second-empty", "var w = ValueArray<int>.UnsafeMoveFrom(ref a);", Local);
Case("read-old", "_ = b[0];", Violation, site: "b[0]");
Case("double-transfer", "var w = ValueArray<int>.UnsafeMoveFrom(ref b);", Violation, site: "b");
Case("old-owner", "a[0] = 7;", Violation, 2, transfer: move.Replace("ref a", "ref b"), site: "a[0]");
Case("chain", "c[0] = 6;", Violation, 2, start + "var c = b; b = new int[1];", site: "c[0]");
Case("span", "s[0] = 3;", Violation, 2, start + "Span<int> s = b;", site: "s[0]");
Case("as-span", "s[0] = 3;", Violation, 2, start + "var s = b.AsSpan();", site: "s[0]");
Case("span-reset", "s = new int[1]; s[0] = 3;", Local, before: start + "Span<int> s = b;");
Case("memory", "m.Span[0] = 3;", Violation, 2, start + "var m = b.AsMemory();", site: "m.Span[0]");
Case("slice", "s[0] = 3;", Unknown, 2, start + "var s = b.AsSpan(0);");
Case("argument", "Write(b);", Unknown, 2);
Case("no-escape-helper", "Observe(b);", Unknown);
Case("field", "cache[0] = 8;", Unknown, 2, start + "cache = b;");
Case("closure", "save();", Unknown, 2, start + "Action save = () => b[0] = 8;");
Case("ref-slot", "r = new int[1]; r[0] = 2;", Unknown, before: start + "ref int[] r = ref a;");
Case("loop", "for (int i=0;i<1;i++) b[i]=2;", Unknown, 2);
Case("finally", "try {} finally { b[0]=4; }", Unknown, 2);
Case("alias-or-fresh", "b[0] = 7;", Unknown, 1, start + "if(flag) b = new int[1];");
Case("one-path", "if(flag) b[0] = 2;", Unknown, 1);
Case("other-array", "b[0]=3;", Local, before: "var a = new int[1]; var b = new int[1];");
Case("same-condition", "if (flag) b[0]=1;", Local, before: start + "if(flag) b = new int[1];");
Case("custom-comparer", "", Unknown, transfer: "var v=ValueArray<int>.UnsafeMoveFrom(ref a, System.Collections.Generic.EqualityComparer<int>.Default);");
Case("before-escape", "", Unknown, before: start + "Observe(a);");
Case("readonly-span", "_ = s[0];", Unknown, before: start + "ReadOnlySpan<int> s = a;");
Case("one-transfer", "b[0] = 9;", Unknown, 1, transfer: "ValueArray<int> v; if(flag) v = ValueArray<int>.UnsafeMoveFrom(ref a); else v = new ValueArray<int>(a);");
Case("post-alias", "var c = b; c[0] = 5;", Violation, 2, site: "b");
Case("replaced-view", "m = new int[1]; m.Span[0] = 9;", Local, before: start + "Memory<int> m = b;");
tests.Add(("last-element", "var a = new int[8]; var b = a; " + move + " b[7]=5; return v[7];", Violation, 2, "b[7]"));
Case("4k-buffer", "a = new int[4096]; a[4095] = 4;", Local, before: "var a = new int[4096]; a[4095] = 1;");
Case("pool", "", Unknown, before: "var a = System.Buffers.ArrayPool<int>.Create().Rent(1); a[0]=0;");
Case("size-limit", new string(' ', 4096), Unknown);
Case("lookalike", "b[0] = 1;", NotTarget, transfer: "var v = Fake.UnsafeMoveFrom(ref a); ");

// Exhaust both choices at a join, then redirect neither, the alias, or the source.
// The runtime comparison below computes the expected snapshot independently.
foreach (var type in new[] { "int", "double" })
    foreach (bool left in new[] { false, true })
        foreach (bool right in new[] { false, true })
            foreach (var reset in new[] { "", "a = new int[1];", "b = new int[1];" })
                foreach (var before in new[] { false, true })
                {
                    string Value(bool alias) => alias ? "a" : "new int[1]";
                    var code = $"var a = new int[1]; int[] b; if(flag) b = {Value(left)}; else b = {Value(right)}; "
                             + (before ? reset : "") + move + (!before ? reset : "") + " b[0]=9; return v[0];";
                    int changed = reset == "" || (!before && reset.StartsWith("a")) ? (left ? 1 : 0) + (right ? 1 : 0) : 0;
                    tests.Add(($"Join{tests.Count}", code.Replace("int", type), changed switch
                    { 0 => Local, 2 => Violation, _ => Unknown }, changed, changed == 2 ? "b[0]" : null));
                }

var source = """
    using System;
    using Immutive.ValueCollections;
    public static class Fake {
        public static ValueArray<int> UnsafeMoveFrom(ref int[] items) => new(items);
    }
    public static class Cases {
        static int[] cache;
        static void Write(int[] data) => data[0] = 6;
        static void Observe(int[] data) { }
        static ValueArray<T> Copy<T>(ref T[] input, System.Collections.Generic.IEqualityComparer<T> comparer = null) {
            var result = new ValueArray<T>(input, comparer);
            input = Array.Empty<T>();
            return result;
        }
    """ + "\n";
for (int i = 0; i < tests.Count; i++)
{
    string code = tests[i].Body;
    source += $"public static double M{i}(bool flag) {{ {code} }}\n";
    var copy = code.Replace("ValueArray<int>.UnsafeMoveFrom", "Copy")
                   .Replace("ValueArray<double>.UnsafeMoveFrom", "Copy");
    source += $"public static double C{i}(bool flag) {{ {copy} }}\n";
}
var tree = CSharpSyntaxTree.ParseText(source + "}", new CSharpParseOptions(LanguageVersion.CSharp12));
var library = MetadataReference.CreateFromFile(typeof(ValueArray<>).Assembly.Location);
var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetDirectoryName(p) == runtime).Select(p => MetadataReference.CreateFromFile(p)).Append(library);
var compilation = CSharpCompilation.Create("Examples", [tree], refs,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
using var buffer = new MemoryStream();
var emit = compilation.Emit(buffer);
if (!emit.Success) throw new Exception(string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
Console.Error.WriteLine("Compiler warnings " + string.Join(",", emit.Diagnostics
    .Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => d.Id).Distinct()));
var existing = await compilation.WithAnalyzers([new ValueCollectionEqualityAnalyzer()]).GetAnalyzerDiagnosticsAsync();
if (existing.Length != 0) throw new Exception(string.Join("\n", existing));
var assembly = Assembly.Load(buffer.ToArray()).GetType("Cases")!;
var model = compilation.GetSemanticModel(tree);
var inspect = new Inspection((IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(library)!);
var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
    .Where(m => m.Identifier.Text.StartsWith("M")).ToArray();
Console.Error.WriteLine($"Runtime {Environment.Version}, Roslyn {typeof(Compilation).Assembly.GetName().Version}, VC diagnostics {existing.Length}");
Console.WriteLine("case,expected,actual,changedPaths,site");
int failures = 0;
for (int i = 0; i < tests.Count; i++)
{
    double Run(string kind, bool flag) => (double)assembly.GetMethod(kind + i)!.Invoke(null, [flag])!;
    int changes = new[] { true, false }.Count(flag => Run("M", flag) != Run("C", flag));
    var (name, _, expected, count, site) = tests[i];
    var body = (IMethodBodyOperation)model.GetOperation(methods[i])!;
    var result = inspect.Check(body);
    var actualSite = result.Site?.ToString();
    Console.WriteLine($"{name},{expected},{result.Kind},{changes},{actualSite}");
    if (actualSite != site || expected != result.Kind || changes != count || changes > 0 && result.Kind == Local)
        failures++;
}
if (failures != 0) throw new Exception($"Failed {failures}");
var bodies = methods.Select(m => (IMethodBodyOperation)model.GetOperation(m)!).ToArray();
try
{
    inspect.Check(bodies[0], new CancellationToken(true));
    throw new Exception("Cancellation was ignored");
}
catch (OperationCanceledException) { }

if (args is ["measure", var path])
{
    using var output = new StreamWriter(path);
    output.WriteLine("round,methods,ms,allocatedBytes");
    for (int i = -3; i < 10; i++)
    {
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        var startTime = System.Diagnostics.Stopwatch.GetTimestamp();
        for (int k = 0; k < bodies.Length; k++)
            if (inspect.Check(bodies[k]).Kind != tests[k].Expected) throw new Exception();
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(startTime);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (i >= 0) output.WriteLine(FormattableString.Invariant($"{i},{bodies.Length},{elapsed.TotalMilliseconds:F4},{allocated}"));
    }
}
