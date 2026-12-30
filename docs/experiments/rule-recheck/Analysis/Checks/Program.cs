using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Immutive.Invariants.Generator;
using Immutive.Purity;

static IEnumerable<T> Read<T>(string file) where T : SyntaxNode =>
    CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot().DescendantNodes().OfType<T>();

// Keep the original declaration and its rules. The app, its generated factory and the UI are not run.
string source = "using System; using System.Collections.Generic; using System.ComponentModel.DataAnnotations; using Immutive.Immutability;\n";
foreach (var marker in Read<ClassDeclarationSyntax>("../products/StructuralView/src/Immutive.Invariants/Invariants.cs")
             .Where(t => t.Identifier.ValueText is "GenerateInvariantFactoryAttribute" or "InvariantAttribute"))
    source += marker.ToFullString() + "\n";
foreach (var app in new[] { "FactorySimulator", "ConfigurationEditor", "BusinessDataManagement" })
    source += Read<RecordDeclarationSyntax>($"../examples/{app}/Model.cs")
        .Single(t => t.AttributeLists.Any(l => l.ToString().Contains("GenerateInvariantFactory"))).ToFullString() + "\n";
source += """
[Immutable] sealed record Probe
{
    public int Value { get; }
    static bool Long(int a, int b) => (a * 21 + b) % 17 <= 10 && (((b ^ 111) << 2) | a) < 120;
    static bool Risky(int a, int b) => checked(a + b) < 4;
    static bool Div(int a, int b) => a / b == 0;
    static bool Clock(int b) => b <= Environment.TickCount;
}
sealed record Unmarked { public int Value { get; } }
[Immutable] sealed record Mutable { public int Value { get; set; } }
""";

var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Select(f => MetadataReference.CreateFromFile(f)).ToArray();
foreach (bool overflow in new[] { false, true })
{
    var input = CSharpCompilation.Create("Trial", [CSharpSyntaxTree.ParseText(source)], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: overflow));
    CSharpGeneratorDriver.Create(new Immutive.Immutability.MarkerGenerator())
        .RunGeneratorsAndUpdateCompilation(input, out var c, out var errors);
    foreach (var error in errors.Concat(c.GetDiagnostics()).Where(d => d.Severity == DiagnosticSeverity.Error))
        throw new Exception(error.ToString());
    int pass = 0, count = 0;
    var policy = new Contracts(c.Assembly, null);
    foreach (string name in new[] { "OperatingWindow", "Budget", "Allocation", "Probe", "Unmarked", "Mutable" })
    {
        var type = c.GetTypeByMetadataName(name)!;
        if (Proof.Immutable(c, type, default) != (name is not ("Unmarked" or "Mutable"))) throw new Exception(name);
        foreach (var m in type.GetMembers().OfType<IMethodSymbol>()
                     .Where(m => m.MethodKind == MethodKind.Ordinary && m.IsStatic && !m.IsImplicitlyDeclared))
        {
            bool accepted = Proof.Pure(c, m, default);
            // Cross-check the underlying analyzer even for operations outside the adapter's grammar.
            var finding = new Inspection(c, default, policy, Assumptions.None(policy), d => throw new Exception(d.Id))
                .Check(m, m.Locations[0]);
            bool expected = m.Name is not ("Risky" or "Div" or "Clock") &&
                (!overflow || name == "Budget" || m.Name == "Ordered");
            if (accepted != expected || accepted != (finding is null)) throw new Exception(m.ToString());
            if (name != "Probe") { count++; if (accepted) pass++; }
            Console.Write($"{name}.{m.Name}={finding?.Id ?? "ok"} ");
        }
    }
    if (count != 5 || pass != (overflow ? 3 : 5)) throw new Exception("unexpected rule count");
    Console.WriteLine($"checked={overflow} app={pass}/{count} rejected=Unmarked,Mutable");
}
