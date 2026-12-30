using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Immutive.Invariants.Generator;

internal static class Matrices
{
    private static IIncrementalGenerator Load(string package)
    {
        using var zip = ZipFile.OpenRead(package);
        using var stream = zip.GetEntry("analyzers/dotnet/cs/Immutive.Invariants.Generator.dll")!.Open();
        using var data = new MemoryStream();
        stream.CopyTo(data);
        return (IIncrementalGenerator)Assembly.Load(data.ToArray()).CreateInstance(typeof(Factory).FullName!)!;
    }

    private static readonly string[] Operators = ["<", "<=", "==", ">=", ">"];
    private static bool Test(int a, int b, int op) => op switch
    {
        0 => a < b, 1 => a <= b, 2 => a == b, 3 => a >= b, 4 => a > b,
        _ => throw new ArgumentException()
    };

    // Compare diagnostics and their exact source locations to exhaustive assignment.
    internal static void Run(string baseline, string? package)
    {
        var before = Load(baseline);
        IIncrementalGenerator now = package == null ? new Factory() : Load(package);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(s => Path.GetFileName(s) is "System.Private.CoreLib.dll" or "System.Runtime.dll"
                or "Immutive.Invariants.dll" or "System.ComponentModel.Annotations.dll" or "System.Collections.dll")
            .Select(s => MetadataReference.CreateFromFile(s));
        var code = new StringBuilder("using Immutive.Invariants;using System.ComponentModel.DataAnnotations;\n");
        List<(int max, int[] ops)> cases = [];
        // A ? B, B ? C, C ? A. Every edge is possible in isolation.
        foreach (int max in new[]{1, 2})
        for (int i = 0; i < 125; i++)
        {
            int[] ops = [i % 5, (i/5) % 5, i/25];
            code.AppendLine($"[GenerateInvariantFactory] sealed partial class M{cases.Count} {{");
            foreach (char key in "ABC") code.AppendLine($"[Range(0,{max})] public int {key} {{ get; }}");
            for (int j = 0; j < 3; j++)
                code.AppendLine($"[Invariant(nameof({"ABC"[j]}),nameof({"BCA"[j]}), Code=\"R\")] static bool R{j}(int a,int b)=>a {Operators[ops[j]]} b;");
            code.AppendLine("}");
            cases.Add((max, ops));
        }
        var tree = CSharpSyntaxTree.ParseText(code.ToString());
        var source = CSharpCompilation.Create("Study", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        if (source.GetDiagnostics().Any(d=>d.Severity == DiagnosticSeverity.Error)) throw new Exception("Invalid input");
        static bool Accepts((int max, int[] ops) test, IEnumerable<int> indexes)
        {
            for(int x=0;x<=test.max;x++)
            for(int y=0;y<=test.max;y++)
            for(int z=0;z<=test.max;z++)
            {
                int[] values=[x,y,z];
                if (indexes.All(j=>Test(values[j],values[(j+1)%3],test.ops[j]))) return true;
            }
            return false;
        }
        GeneratorDriverRunResult Inspect(IIncrementalGenerator generator) =>
            CSharpGeneratorDriver.Create(generator.AsSourceGenerator()).RunGenerators(source).GetRunResult();
        var old = Inspect(before);
        var actual = Inspect(now);
        if (old.Diagnostics.Length != 0 || actual.GeneratedTrees.Length != cases.Count ||
            !old.GeneratedTrees.Select(t=>t.ToString()).SequenceEqual(actual.GeneratedTrees.Select(t=>t.ToString())))
            throw new Exception("Unexpected source or baseline difference");
        HashSet<int> flagged = [];
        foreach (var d in actual.Diagnostics)
        {
            if (d.Id != "INV005" || d.Severity != DiagnosticSeverity.Info) throw new Exception(d.ToString());
            var methods = d.AdditionalLocations.Prepend(d.Location)
                .Select(l=>tree.GetRoot().FindNode(l.SourceSpan).AncestorsAndSelf().OfType<MethodDeclarationSyntax>().First()).ToArray();
            int n = methods.Select(m=>int.Parse(((ClassDeclarationSyntax)m.Parent!).Identifier.ValueText[1..])).Distinct().Single();
            int[] indexes = methods.Select(m=>int.Parse(m.Identifier.ValueText[1..])).ToArray();
            if (!flagged.Add(n) || indexes.Length < 2 || Accepts(cases[n],indexes) ||
                methods.Any(m=>!d.GetMessage().Contains(m.Identifier.ValueText))) throw new Exception(d.ToString());
        }
        for (int n=0;n<cases.Count;n++)
            if (flagged.Contains(n) == Accepts(cases[n],[0,1,2])) throw new Exception($"Mismatch {n}");
        Console.WriteLine($"{cases.Count} models, 1.3.0: 0, candidate: {flagged.Count} conflicts. All paths and sources verified.");
        for (int i=0;i<6;i++)
        {
            foreach(var (name,generator) in i%2==0 ? new[]{("old",before),("new",now)} : new[]{("new",now),("old",before)})
            {
                var start = GC.GetTotalAllocatedBytes(true);
                var watch = Stopwatch.StartNew();
                _ = Inspect(generator);
                watch.Stop();
                Console.WriteLine($"{name} {watch.Elapsed.TotalMilliseconds:F1} ms {GC.GetTotalAllocatedBytes(true)-start} B");
            }
        }
    }
}
