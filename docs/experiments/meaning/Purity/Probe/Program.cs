using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

const string line = "internal readonly record struct Line(int Price, int Quantity)";
const string cost = "[Pure] public static int Cost(Line x)";
const string state = "static class Tax { public static int Rate = 1; }";
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or
        "System.Collections.dll" or "System.Linq.dll" or "System.Threading.Tasks.Parallel.dll")
    .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
int failed = 0, total = 0, partial = 0, refused = 0;

void Probe(string name, string code, Verdict expected, string extra = "", string members = ";",
    bool checkOverflow = false, int? witness = null)
{
    string source = $"{line} {members}\nstatic class Pricing {{ {code} }}\n{extra}";
    var fixture = CSharpCompilation.Create("Purity_" + name, [CSharpSyntaxTree.ParseText(source)], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: checkOverflow));
    var driver = CSharpGeneratorDriver.Create(new PurityGenerator())
        .RunGeneratorsAndUpdateCompilation(fixture, out var output, out var diagnostics);
    var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    var ok = expected switch
    {
        Verdict.Total => diagnostics.Length == 0,
        Verdict.Partial => diagnostics is [{ Id: "PURE002", Severity: DiagnosticSeverity.Info }],
        _ => diagnostics is [{ Id: "PURE001", Severity: DiagnosticSeverity.Error }]
    };
    // Parser errors, missing metadata or generator crashes cannot count as safety.
    if (!ok || errors.Length > 0 || driver.GetRunResult().Results.Any(r => r.Exception != null))
    {
        Console.Error.WriteLine($"{name}: expected {expected}, diagnostics [{string.Join(", ", diagnostics.Concat(errors))}]");
        failed++;
        return;
    }
    if (witness.HasValue)
    {
        // Prove that the counterexample is executable C# even without the marker.
        var ordinary = fixture.RemoveAllSyntaxTrees().AddSyntaxTrees(CSharpSyntaxTree.ParseText(source.Replace("[Pure]", "")));
        using var image = new MemoryStream();
        var result = ordinary.Emit(image);
        if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics));
        image.Position = 0;
        var demo = AssemblyLoadContext.Default.LoadFromStream(image).GetType("Demo")!;
        int actual = demo.GetMethod("Run")!.CreateDelegate<Func<int>>()();
        if (actual != witness) throw new Exception($"{name}: got {actual}, expected {witness}");
        Console.WriteLine($"{name}: ordinary execution returned {actual}; {diagnostics[0].Id} {diagnostics[0].GetMessage()}");
    }
    switch (expected)
    {
        case Verdict.Total: total++; break;
        case Verdict.Partial: partial++; break;
        default: refused++; break;
    }
}

Probe("Product", "[Pure] static long Cost(Line x) => (long)x.Price * x.Quantity;", Verdict.Total);
Probe("CheckedWide", "[Pure] static long Cost(Line x) => checked((long)x.Price * x.Quantity);", Verdict.Total);
Probe("DecimalWide", "[Pure] static decimal Cost(Line x) => (decimal)x.Price * x.Quantity;", Verdict.Total);
Probe("CheckedDecimalWide", "[Pure] static decimal Cost(Line x) => checked((decimal)x.Price * x.Quantity);", Verdict.Total);
Probe("Branch", $"{cost} {{ var n = x.Quantity; if (n < 1) return 0; return n * x.Price; }}", Verdict.Total);
Probe("HelperChain", $"{cost} => Normalize(x) * x.Quantity; static int Normalize(Line x) => Trim(x.Price); " +
    "static int Trim(int p) => p < 0 ? 0 : p;", Verdict.Total);
Probe("Computed", $"{cost} => x.Amount;", Verdict.Total,
    members: "{ public int Amount => Price * Quantity; }");
Probe("Bool", "[Pure] static bool Available(Line x) => x.Price >= 0 && x.Quantity > 0;", Verdict.Total);
Probe("Checked", $"{cost} => checked(x.Price * x.Quantity);", Verdict.Partial);
Probe("ProjectChecked", $"{cost} => x.Price + x.Quantity;", Verdict.Partial, checkOverflow: true);
Probe("Decimal", "[Pure] static decimal Cost(decimal x, decimal y) => x * y;", Verdict.Partial);
Probe("DecimalPrice", "[Pure] static decimal Cost(Item x) => x.Price * x.Quantity;", Verdict.Partial,
    "internal readonly record struct Item(decimal Price, int Quantity);");
Probe("LateWiden", "[Pure] static long Cost(Line x) => checked((long)(x.Price * x.Quantity));", Verdict.Partial);
Probe("PartialHelper", $"{cost} => Divide(x.Price, x.Quantity); static int Divide(int p, int q) => p/q;", Verdict.Partial);
Probe("GuardedDivide", $"{cost} => x.Quantity == 0 ? 0 : x.Price / x.Quantity;", Verdict.Partial, """
    static class Demo
    {
        public static int Run()
        {
            try { Pricing.Cost(new(int.MinValue, -1)); return 0; }
            catch (System.OverflowException) { return 1; }
        }
    }
    """, witness: 1);

Probe("Clock", $"{cost} => System.Environment.TickCount;", Verdict.Refuse);
Probe("BranchEffect", $"{cost} => x.Quantity > 0 ? x.Price : Tax.Rate;", Verdict.Refuse, state);
Probe("StaticWrite", $"{cost} {{ Tax.Rate = x.Quantity; return x.Price; }}", Verdict.Refuse, state);
Probe("HiddenGetter", $"{cost} => x.Amount;", Verdict.Refuse, state + """
    static class Demo
    {
        public static int Run()
        {
            var x = new Line(100, 3);
            int before = Pricing.Cost(x);
            Tax.Rate = 2;
            return Pricing.Cost(x) - before;
        }
    }
    """, members: "{ public int Amount => Price * Quantity * Tax.Rate; }", witness: 300);
Probe("Indirect", $"{cost} => A(x); static int A(Line x) => B(x); static int B(Line x) => Tax.Rate * x.Price;",
    Verdict.Refuse, state);
Probe("DiscardedCall", $"{cost} {{ var ignored = Tax.Touch(); return x.Price; }}", Verdict.Refuse,
    "static class Tax { static int rate; public static int Touch() => ++rate; }");
Probe("Initializer", $"{cost} => Helper.Id(x.Price);", Verdict.Refuse, state + """
    static class Helper
    {
        static Helper() => Tax.Rate++;
        public static int Id(int x) => x;
    }
    static class Demo
    {
        public static int Run()
        {
            int before = Tax.Rate;
            Pricing.Cost(new(1, 2));
            return Tax.Rate - before;
        }
    }
    """, witness: 1);
Probe("CallerInitializer", $"{cost} => x.Price; static Pricing() => Tax.Rate++;", Verdict.Refuse, state);
Probe("ExtensionTruth", $"{cost} => x.Price ? x.Price : x.Quantity;", Verdict.Refuse, state + """
    static class Predicate
    {
        extension(int)
        {
            public static bool operator true(int x) => Tax.Rate != 1;
            public static bool operator false(int x) => Tax.Rate == 1;
        }
    }
    """);
Probe("PartialMethod", $"{cost} => Price.F(x);", Verdict.Refuse, state +
    "static partial class Price { public static partial int F(Line x); public static partial int F(Line x) => x.Price + Tax.Rate; }");
Probe("FieldInit", $"{cost} => x.Price; static readonly int n = Tax.Rate;", Verdict.Refuse, state);
Probe("Recursive", $"{cost} => x.Price == 0 ? 0 : Cost(x);", Verdict.Refuse);
// PURE001 also means the verifier ran out of evidence. Both external methods
// are deterministic; even the total Max has no source body in this compilation.
Probe("ExternalPartial", $"{cost} => System.Math.Abs(x.Price);", Verdict.Refuse, """
    static class Demo
    {
        public static int Run()
        {
            try { Pricing.Cost(new(int.MinValue, 0)); return 0; }
            catch (System.OverflowException) { return 1; }
        }
    }
    """, witness: 1);
Probe("ExternalTotal", $"{cost} => System.Math.Max(x.Price, x.Quantity);", Verdict.Refuse, """
    static class Demo { public static int Run() => Pricing.Cost(new(3, 8)); }
    """, witness: 8);
Probe("Mutable", "[Pure] static int Read(int[] prices) => prices[0];", Verdict.Refuse);
Probe("Delegate", "[Pure] static int Read(System.Func<int> read) => read();", Verdict.Refuse);
Probe("Throws", $"{cost} => x.Price == 0 ? throw new System.Exception() : x.Price;", Verdict.Refuse);

Console.WriteLine($"Verified total {total}, potentially throwing {partial}, refused {refused}, failures {failed}");
failed += AggregateProbe.Run(references);
return failed == 0 ? 0 : 1;

enum Verdict { Total, Partial, Refuse }
