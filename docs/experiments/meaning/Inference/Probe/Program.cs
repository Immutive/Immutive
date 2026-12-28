using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

const string inputs = "internal readonly record struct Inputs(int A, int B, bool Live)";
const string start = "public static int Start(Inputs s)";
const string effect = "static class Source { static int n; public static int Helper(Inputs s) => ++n; }";

var references = new[] { typeof(object).Assembly, typeof(Parallel).Assembly, System.Reflection.Assembly.Load("System.Runtime") }
    .Select(assembly => MetadataReference.CreateFromFile(assembly.Location)).ToArray();
int failures = 0, refusals = 0;

// Each negative is a valid C# program. Compiler errors, warnings and crashes
// must not be mistaken for a deliberate rejection by the generator.
void Probe(string name, string methods, string extra = "", string members = ";", bool overflow = false, bool accept = false, string ns = "")
{
    string source = $"{inputs} {members}\n[Derive] internal static partial class Calc {{ {methods} }}\n{extra}";
    if (ns.Length != 0) source = $"namespace {ns};\n" + source;
    var compilation = CSharpCompilation.Create("Probe_" + name, [CSharpSyntaxTree.ParseText(source)], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: overflow));
    var driver = CSharpGeneratorDriver.Create(new DeriveGenerator())
        .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
    var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    bool rejected = diagnostics.Any(d => d.Id == "DEP001" && d.Severity == DiagnosticSeverity.Error);
    if (rejected == accept || errors.Length > 0 || driver.GetRunResult().Results.Any(r => r.Exception != null) ||
        diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error && d.Id != "DEP001"))
    {
        Console.Error.WriteLine($"{name}: expected {(accept ? "success" : "DEP001 error")}, got {string.Join("\n", diagnostics.Concat(errors))}");
        failures++;
        return;
    }
    if (!accept)
    {
        refusals++;
        return;
    }
    using var image = new MemoryStream();
    var result = output.Emit(image);
    if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics));
    image.Position = 0;
    var test = AssemblyLoadContext.Default.LoadFromStream(image).GetType(ns == "" ? "Test" : ns + ".Test")!;
    int triples = test.GetMethod("Run")!.CreateDelegate<Func<int>>()();
    Console.WriteLine($"{name}: {triples} two-step paths match ordinary calls");
}

Probe("Pure", """
    public static int Start(Inputs s) => s.A + s.B;
    public static int Mix(Inputs s) { var t = Start(s); return t * (s.Live ? 3 : 2); }
    public static bool Ready(Inputs s) => s.Live && (s.A < s.B || Mix(s) == 0);
    public static int Gate(Inputs s) { if (Ready(s)) return s.A; return s.B - s.A; }
    public static int Pick(Inputs s) => s.Live ? s.A : s.B;
    public static bool Read(Inputs s) => s.Live & (s.A < s.B);
    public static int Repeat(Inputs s) { var x = Pick(s); for (int i = 0; i < 3; i++) x = x * 3 + i; return x; }
    public static int Echo(Inputs s) => Pick(s);
    public static (int, bool) Pair(Inputs s) => (Gate(s), Ready(s));
    """, """
    internal static class Test
    {
        public static int Run()
        {
            Inputs[] cases = [new(0,0,false), new(0,0,true), new(0,1,true), new(1,0,true),
                              new(-1,1,true), new(1,1,false), new(int.MaxValue,1,true)];
            foreach (var seed in cases)
            {
                var a = Calc.Capture(seed);
                foreach (var s in cases)
                {
                    var b = a.Update(s);
                    // Pick can return the same value even as its active input changes.
                    foreach (var t in cases)
                    {
                        var c = b.Update(t);
                        var reads = Calc.Input.Live | (t.Live ? Calc.Input.A : Calc.Input.B);
                        var all = Calc.Input.Live | Calc.Input.A | Calc.Input.B;
                        if (c.Start != Calc.Start(t) || c.Mix != Calc.Mix(t) || c.Ready != Calc.Ready(t)
                            || c.Gate != Calc.Gate(t) || c.Pair != Calc.Pair(t) || c.Pick != Calc.Pick(t)
                            || c.Echo != Calc.Echo(t) || c.Reads(Calc.Node.Echo) != reads
                            || c.Read != Calc.Read(t) || c.Reads(Calc.Node.Read) != all
                            || c.Reads(Calc.Node.Ready) != (t.Live ? all : Calc.Input.Live)
                            || c.Repeat != Calc.Repeat(t)
                            || a.Pair != Calc.Pair(seed) || b.Pair != Calc.Pair(s))
                            throw new System.Exception($"Mismatch on {seed} -> {s} -> {t}");
                    }
                }
            }
            return cases.Length * cases.Length * cases.Length;
        }
    }
    """, accept: true, ns: "Example.Playback");

// Without the built-in bool check, capturing (3,5,false), flipping Flag,
// then updating with the same input kept 5 while the ordinary call returned 3.
static string Truth(string type) => $$"""
    static class Predicates
    {
        public static bool Flag { get; set; }
        extension({{type}})
        {
            public static bool operator true({{type}} x) => Flag;
            public static bool operator false({{type}} x) => !Flag;
        }
    }
    """;
Probe("IfOperator", $"{start} {{ if (s.A) return s.A; return s.B; }}", Truth("int"));
Probe("ConditionalOperator", $"{start} => (s.A,s.B) ? s.A : s.B;", Truth("(int,int)"));
Probe("NameCollision", "public static int Changed(Inputs s) => s.A;");
Probe("Clock", $"{start} => System.Environment.TickCount;");
Probe("HiddenBranch", $"{start} => s.Live ? s.A : State.Value;", "static class State { public static int Value = 1; }");
Probe("Getter", $"{start} => s.A;", members: "{ readonly int a = A; public int A => a + System.Environment.TickCount; }");
Probe("Recursion", $"{start} => s.Live ? Loop(s) : s.A; public static int Loop(Inputs s) => Start(s);");
Probe("Checked", $"{start} => checked(s.A + s.B);");
Probe("ProjectChecked", $"{start} => s.A + s.B;", overflow: true);
Probe("Cast", $"{start} => (short)s.A + s.B;");
Probe("Divide", $"{start} => s.A / s.B;");
Probe("Throw", $"{start} => s.Live ? s.A : throw new System.Exception();");
Probe("UnusedEffect", $"{start} {{ var x = Source.Helper(s); return s.A; }}", effect);
Probe("OtherSymbol", $"{start} => Source.Helper(s); public static int Helper(Inputs s) => s.A;", effect);
Probe("CounterMutation", $"{start} {{ for (int i = 0; i < 4; i++) i = s.A; return s.B; }}");
Probe("OtherInput", $"{start} => Helper(s with {{ A = s.B }}); public static int Helper(Inputs s) => s.A;");

Console.WriteLine($"DEP001 errors in {refusals} negative fixtures, {failures} failures");
return failures == 0 ? 0 : 1;
