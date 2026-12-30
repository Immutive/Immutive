using System.Globalization;
using System.Numerics;
using System.Runtime.Loader;
using System.Text.Json;
using Immutive.ValueCollections;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(args[0]);
var analyzer = (DiagnosticAnalyzer)Activator.CreateInstance(assembly.GetType("Immutive.Purity.PurityAnalyzer", true)!)!;
var generator = (IIncrementalGenerator)Activator.CreateInstance(assembly.GetType("Immutive.Purity.MarkerGenerator", true)!)!;
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or "System.Collections.dll")
    .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
var cases = new List<object>();
var source = "using System.Collections.Generic;\n" + File.ReadAllText("FloatingPointComparers.cs");
var boundary = source.IndexOf("private sealed class NullableComparer", StringComparison.Ordinal);
source = source[..boundary].Replace("public bool Equals(", "[Immutive.Purity.Pure] public bool Equals(")
    .Replace("public int GetHashCode(", "[Immutive.Purity.Pure] public int GetHashCode(") + source[boundary..];
var writer = File.ReadAllText("Writer.cs").Replace("internal override", "[Immutive.Purity.Pure] internal override");
foreach (bool injectClock in new[] { false, true })
{
    var methods = injectClock ? source.Replace("x.Equals(y)", "x.Equals(System.Environment.TickCount)")
        .Replace("double.NaN.GetHashCode() : value.GetHashCode()", "double.NaN.GetHashCode() : ((double)System.Environment.TickCount).GetHashCode()")
        .Replace("float.NaN.GetHashCode() : value.GetHashCode()", "float.NaN.GetHashCode() : ((float)System.Environment.TickCount).GetHashCode()") : source;
    var report = injectClock ? writer.Replace("levels * 2", "System.Environment.TickCount") : writer;
    var trees = new[] { CSharpSyntaxTree.ParseText(methods, path: "Comparers.cs"),
                        CSharpSyntaxTree.ParseText(report, path: "Writer.cs") };
    var compilation = CSharpCompilation.Create("ProbeInput", trees, references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    CSharpGeneratorDriver.Create(generator).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generated);
    var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Concat(generated).ToArray();
    if (errors.Length != 0) throw new Exception(string.Join(", ", errors.AsEnumerable()));
    var diagnostics = await output.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync();
    var results = new Dictionary<string, string>();
    foreach (var tree in trees)
    foreach (var method in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m => m.AttributeLists.Any()))
    {
        var name = ((ClassDeclarationSyntax)method.Parent!).Identifier.Text + "." + method.Identifier.Text;
        var diagnosis = diagnostics.SingleOrDefault(d => d.Location.SourceTree == tree && method.Span.Contains(d.Location.SourceSpan));
        var expected = injectClock ? "PURE001" : args[1] == "beta.7" ? "PURE003" : name == "Report.Indent" ? "PURE002" : null;
        if (diagnosis?.Id != expected) throw new Exception($"{name}: expected {expected}, got {diagnosis}");
        results.Add(name, diagnosis?.Id ?? "clean");
    }
    if (results.Count != 5 || diagnostics.Length != results.Count(x => x.Value != "clean"))
        throw new Exception("Unexpected result count or analyzer error: " + string.Join(", ", diagnostics));
    cases.Add(new { injectClock, results });
}

var cultures = new[] { "", "fr-FR", "tr-TR" };
float[] singles = [0f, -0f, float.Epsilon, -1.5f, float.MaxValue, float.NegativeInfinity, float.PositiveInfinity,
    float.NaN, BitConverter.UInt32BitsToSingle(0x7fc00001), BitConverter.UInt32BitsToSingle(0xffc00002)];
double[] doubles = [0d, -0d, double.Epsilon, -1.5d, double.MaxValue, double.NegativeInfinity, double.PositiveInfinity,
    double.NaN, BitConverter.UInt64BitsToDouble(0x7ff8000000000001), BitConverter.UInt64BitsToDouble(0xfff8000000000002)];
var hashes = new List<int[]>();
foreach (var culture in cultures)
{
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
    var values = Check(singles, FloatingPointComparers.Single).Concat(Check(doubles, FloatingPointComparers.Double)).ToArray();
    if (hashes.Count > 0 && !hashes[0].SequenceEqual(values)) throw new Exception("Culture-sensitive hashes");
    hashes.Add(values);
    var test = new Report();
    if (test.Indent("x", 0) != "x" || test.Indent("x", 2) != "\u00a0\u00a0\u00a0\u00a0x")
        throw new Exception("Unexpected indentation");
    foreach (int levels in new[] { -1, int.MaxValue })
    {
        try { test.Indent("x", levels); throw new Exception("Expected a negative count"); }
        catch (ArgumentOutOfRangeException e) when (e.ParamName == "count") { }
    }
}
Console.WriteLine(JsonSerializer.Serialize(new {
    runtime = Environment.Version.ToString(), roslyn = typeof(Compilation).Assembly.GetName().Version!.ToString(),
    cases, cultures, pairsPerCulture = singles.Length * singles.Length + doubles.Length * doubles.Length,
    hashSamples = hashes[0], indentLevels = new[] { 0, 2 }, negativeCountExceptions = new[] { -1, int.MaxValue }
}));

static int[] Check<T>(T[] inputs, IEqualityComparer<T> comparer) where T : struct, IFloatingPointIeee754<T>
{
    foreach (var x in inputs)
    foreach (var y in inputs)
    {
        bool same = x == y || T.IsNaN(x) && T.IsNaN(y);
        if (x.Equals(y) != same || comparer.Equals(x, y) != same ||
            same && comparer.GetHashCode(x) != comparer.GetHashCode(y) ||
            comparer.GetHashCode(x) != (T.IsNaN(x) ? T.NaN : x).GetHashCode())
            throw new Exception($"Mismatch for {typeof(T)} {x} and {y}");
    }
    return inputs.Select(value => value.GetHashCode()).ToArray();
}
