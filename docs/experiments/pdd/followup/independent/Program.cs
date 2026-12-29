using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Immutive.Invariants;
using Immutive.Invariants.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

var source = Console.In.ReadToEnd();
var tree = CSharpSyntaxTree.ParseText(source);
var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Select(path => MetadataReference.CreateFromFile(path));
var input = CSharpCompilation.Create("IndependentExamples", [tree], refs,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var driver = CSharpGeneratorDriver.Create(new Factory().AsSourceGenerator(), new Sibling())
    .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
var result = driver.GetRunResult();
foreach (var generator in result.Results)
    if (generator.Exception != null) throw generator.Exception;
using var stream = new MemoryStream();
var emit = output.Emit(stream);
var errors = emit.Diagnostics.Concat(diagnostics).Where(d => d.Severity == DiagnosticSeverity.Error);
if (errors.Any()) throw new InvalidOperationException(string.Join("\n", errors));
var assembly = Assembly.Load(stream.ToArray());
var generated = string.Join("", result.Results[0].GeneratedSources.Select(s => s.SourceText.ToString()));

// Replay the actual factory on each pair, rather than inferring one rule's result from
// the aggregate bool. Every model deliberately contains mutually exclusive rules.
string[] Invoke(string name, int first, int? second = null)
{
    object?[] values = second == null ? [first, null, null] : [first, second.Value, null, null];
    bool ok = (bool)assembly.GetType(name)!.GetMethod("TryCreate")!.Invoke(null, values)!;
    var bad = ((IReadOnlyList<Violation>)values[^1]!).Select(v => v.Code).ToArray();
    if (ok != (values[^2] != null) || ok != (bad.Length == 0)) throw new Exception(name);
    return bad;
}
var replay = new List<string[]>();
for (int i = 0; i < 100; i++)
{
    string name = $"Qty{i}";
    var type = assembly.GetType(name)!;
    var a = type.GetProperty("A")!.GetCustomAttribute<System.ComponentModel.DataAnnotations.RangeAttribute>()!;
    var b = type.GetProperty("B")!.GetCustomAttribute<System.ComponentModel.DataAnnotations.RangeAttribute>()!;
    for (long x = (int)a.Minimum; x <= (int)a.Maximum; x++)
        for (long y = (int)b.Minimum; y <= (int)b.Maximum; y++)
            replay.Add(Invoke(name, (int)x, (int)y));
}
Console.WriteLine(JsonSerializer.Serialize(new
{
    generatedSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(generated))),
    findings = diagnostics.Where(d => d.Id == "INV004").Select(d => new
    {
        line = d.Location.GetLineSpan().StartLinePosition.Line + 1,
        text = tree.GetText().ToString(d.Location.SourceSpan),
        message = d.GetMessage(),
        info = d.Severity == DiagnosticSeverity.Info
    }),
    replay,
    shadowAcceptsOne = Invoke("Shift", 1).Length == 0,
    shadowRejectsZero = Invoke("Shift", 0).SequenceEqual(["Fits"])
}));

// Before generation the unqualified Limit resolves to Defaults.Limit (9).
// After generation this member takes precedence. An input of 1 now passes.
sealed class Sibling : ISourceGenerator
{
    public void Initialize(GeneratorInitializationContext context) { }
    public void Execute(GeneratorExecutionContext context) =>
        context.AddSource("Shadow.g.cs", "public sealed partial class Shift { public const int Limit = 0; }");
}
