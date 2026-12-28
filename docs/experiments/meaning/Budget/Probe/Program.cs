using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Run the real generator against source variations of Sales. A compiler error or a
// crashing generator is not an acceptable substitute for a PLAN001 diagnostic.
string Read(string name)
{
    using var input = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);
    return input.ReadToEnd();
}

var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
    .Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
var baseInput = CSharpCompilation.Create("ProbeCases", references: references,
    options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
    .AddSyntaxTrees(CSharpSyntaxTree.ParseText("global using System; global using System.Collections.Generic; global using System.Linq;"),
                    CSharpSyntaxTree.ParseText(Read("Shared.cs")), CSharpSyntaxTree.ParseText(Read("Snapshot.cs")),
                    CSharpSyntaxTree.ParseText(Read("Window.cs")));
var source = Read("Sales.cs");
var shadow = source.Replace("Sales", "row").Replace("int Memo = 0);",
    "int Memo = 0) { public int Net(Line x) => 1234; }");
Check("Shadow", shadow + """
    static class Test {
        public static (long, long) Run() {
            var rows = Shared<Line>.Create(1, i => new Line(77));
            if (rows[0].Net(rows[0]) != 1234) throw new Exception();
            return (row.Total(rows), row.CaptureTotal(rows, 32).Value);
        }
    }
    """, 0);
Check("Overloads", source + """
    internal static partial class Sales {
        [Plan] public static bool Total(Shared<Line> rows, int n) => Largest(rows) > n;
    }
    """, 2);
Check("HiddenClock", source.Replace("x.Cancelled ? 0 : x.Amount", "Environment.TickCount"), 3);
Check("Division", source.Replace("x.Cancelled ? 0 : x.Amount", "100 / x.Amount"), 3);
Check("NarrowSum", source.Replace("long Total", "int Total").Replace("(long)Net(x)", "Net(x)"), 1);
Check("WrongInput", source.Replace("rows.Sum", "rows.Skip(1).Sum"), 1);

void Check(string name, string code, int expected)
{
    var input = baseInput.AddSyntaxTrees(CSharpSyntaxTree.ParseText(code));
    var run = CSharpGeneratorDriver.Create(new Planner().AsSourceGenerator())
        .RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics).GetRunResult();
    var errors = output.GetDiagnostics().Where(x => x.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length != 0 || run.Results.Single().Exception != null || diagnostics.Length != expected ||
        diagnostics.Any(d => d.Id != "PLAN001" || d.Severity != DiagnosticSeverity.Error))
        throw new Exception($"{name}: {string.Join("\n", diagnostics)} {string.Join("\n", errors.Select(e => e.ToString()))}");
    if (expected != 0)
    {
        Console.WriteLine($"{name}: {expected} x PLAN001");
        return;
    }
    using var image = new MemoryStream();
    var emit = output.Emit(image);
    if (!emit.Success) throw new Exception(string.Join("\n", emit.Diagnostics));
    var test = Assembly.Load(image.ToArray()).GetType("Test")!;
    var (direct, generated) = test.GetMethod("Run")!.CreateDelegate<Func<(long, long)>>()();
    if (direct != 77 || generated != direct) throw new Exception($"Direct {direct}, generated {generated}");
    Console.WriteLine($"{name}: direct {direct}, generated {generated}");
}
