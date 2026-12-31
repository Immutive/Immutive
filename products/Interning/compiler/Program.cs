using System.Collections.Immutable;
using Immutive.Interning;
using Immutive.Interning.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

const string prefix = "#nullable enable\nusing Immutive.Interning;\n";
const string price = "[Internable] public sealed partial record Price(string Code, decimal Amount);";
const string valid = price + "[Internable] public sealed partial record Line(Price? Price, int Count);";
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Append(typeof(InterningContext).Assembly.Location).Distinct()
    .Select(x => MetadataReference.CreateFromFile(x));
var template = CSharpCompilation.Create("Contract", references: references,
    options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new ShapeAnalyzer());

static void Check(bool condition, string reason)
{
    if (!condition) throw new InvalidOperationException(reason);
}

CSharpCompilation Compile(string source) => template.AddSyntaxTrees(CSharpSyntaxTree.ParseText(prefix + source));
static GeneratorDriver Driver() => CSharpGeneratorDriver.Create(new InternGenerator().AsSourceGenerator());

var invalid = new[] {
    "[Internable] public sealed partial record X(int[] Items);",
    "[Internable] public sealed partial record X(object State);",
    "[Internable] public partial record X(int Value);",
    "[Internable] public sealed partial record X(int Value) { private int Hidden = 2; }",
    "[Internable] public sealed partial record X(int Value) { public int Time => System.Environment.TickCount; }",
    "[Internable] public sealed partial record X(int Value); public sealed partial record X { }",
    "[Internable] public sealed partial record X<T>(T Value);",
    "[Internable] public sealed partial record X(X? Next, int Value);",
    "public sealed record Child(int Id); [Internable] public sealed partial record X(Child Value);",
    "[Internable] public sealed partial record X(Y? C, int I); [Internable] public sealed partial record Y(X? D, int J);",
    "[Internable] public sealed partial record X(int[] V); [Internable] public sealed partial record Parent(X Child);"
};
foreach (string source in invalid)
{
    var driver = Driver().RunGeneratorsAndUpdateCompilation(Compile(source), out _, out var diagnostics);
    Check(diagnostics.Any(d => d.Id == "INTERN001" && d.Severity == DiagnosticSeverity.Error)
          && driver.GetRunResult().GeneratedTrees.IsEmpty, source);
}

var original = Compile(valid);
var baseline = Driver().RunGeneratorsAndUpdateCompilation(original, out var generated, out var errors);
Check(errors.IsEmpty && baseline.GetRunResult().GeneratedTrees.Length == 2, "Missing adapters");
var clean = await generated.WithAnalyzers(analyzers).GetAllDiagnosticsAsync();
Check(!clean.Any(d => d.Severity == DiagnosticSeverity.Error), string.Join("\n", clean));

// A second generator can contribute storage after the generator has inspected the user's model.
var added = generated.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
    "public sealed partial record Price { public int Extra { get; init; } }", path: "peer.g.cs"));
Check((await added.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync()).Any(d => d.Id == "INTERN002"),
    "Unexpected contribution to the final type");
var manual = Compile("""
    public sealed class Fake : IInternable<Fake>
    {
        public static Fake NormalizeChildren(InterningContext c, Fake v) => v;
        public static int StructuralHash(Fake v) => 0;
        public static bool StructuralEquals(Fake a, Fake b) => true;
    }
    """);
Check((await manual.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync()).Any(d => d.Id == "INTERN002"),
    "An unchecked adapter was accepted");

var missing = Compile(price + "public static class Call { public static Price Read(InterningContext c, Price p) => c.Intern(p); }");
Check(missing.GetDiagnostics().Any(d => d.Id == "CS0311"), "Missing generator must fail at use");

// Reuse the driver across a change, a rejected intermediate edit and a repair.
var changed = valid.Replace("decimal Amount", "decimal Amount, long Tax");
foreach (string edit in new[] { changed, changed.Replace("long Tax", "int[] Tax"), valid })
{
    var current = original.ReplaceSyntaxTree(original.SyntaxTrees.Single(), CSharpSyntaxTree.ParseText(prefix + edit));
    baseline = baseline.RunGeneratorsAndUpdateCompilation(current, out var result, out var diagnostics);
    var trees = baseline.GetRunResult().GeneratedTrees;
    if (edit.Contains("int[]"))
    {
        Check(trees.IsEmpty && diagnostics.Any(d => d.Id == "INTERN001"), "Stale adapter after invalid edit");
        continue;
    }
    Check(diagnostics.IsEmpty && trees.Length == 2 &&
          !result.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error), "Failed incremental edit");
    Check(trees.Any(t => t.ToString().Contains("left.@Tax")) == edit.Contains("long Tax"), "Stale tax comparison");
}
Console.WriteLine($"PASS {invalid.Length} invalid shapes, missing generator, manual/peer adapters, incremental change and recovery");
