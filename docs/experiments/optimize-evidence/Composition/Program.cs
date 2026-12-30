using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

string Source(string name)
{
    using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!);
    return reader.ReadToEnd();
}
var source = Source("Production.cs");
var scenario = Source("Scenario.cs");
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Select(path => MetadataReference.CreateFromFile(path)).ToArray();

async Task Run(string test, string input, string expected, int? mask = null)
{
    var tree = CSharpSyntaxTree.ParseText(input, path: "Production.cs");
    var initial = CSharpCompilation.Create("Study" + Guid.NewGuid().ToString("N"), [tree], references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
    CSharpGeneratorDriver.Create(new Immutive.Immutability.MarkerGenerator().AsSourceGenerator(),
        new Immutive.Purity.MarkerGenerator().AsSourceGenerator(),
        new Immutive.StructuralView.Generator.StructureSchemaGenerator().AsSourceGenerator(),
        new Immutive.Invariants.Generator.Factory().AsSourceGenerator())
        .RunGeneratorsAndUpdateCompilation(initial, out var code, out var issues);
    Check(issues.Concat(code.GetDiagnostics()));
    var checks = await code.WithAnalyzers([new Immutive.Immutability.ImmutabilityAnalyzer(),
        new Immutive.Purity.PurityAnalyzer(), new Immutive.Invariants.Generator.Guard()])
        .GetAnalyzerDiagnosticsAsync();
    var plan = Decision.Discover(code, tree, checks);
    if (plan.Name != expected)
        throw new Exception($"{test}: expected {expected}, got {plan}. {string.Join(" / ",checks)}");
    if (plan.Editor != ((mask.GetValueOrDefault(31) & 16) != 0) || plan.Field != (test == "redirect" ? "Station" : "Units"))
        throw new Exception($"Failed to discover {test}: {plan}");
    var alias = input.Split('\n').Single(line => line.StartsWith("using Rows = "));
    var emitted = plan.Emit();
    if (test == "five" && args.Contains("--show")) Console.WriteLine(emitted);
    var target = code.AddSyntaxTrees(CSharpSyntaxTree.ParseText(alias+"\n"+emitted),
        CSharpSyntaxTree.ParseText(alias+"\n"+scenario,
            new CSharpParseOptions(preprocessorSymbols:[test.Replace('-', '_').ToUpperInvariant()])));
    using var pe = new MemoryStream();
    var result = target.Emit(pe);
    Check(result.Diagnostics);
    var main = Assembly.Load(pe.ToArray()).GetType("Scenario")!.GetMethod("Run")!;
    var counts = (string)main.Invoke(null,null)!;
    string wanted = expected == "full" ? "32,0,0" :
        !plan.Editor ? "0,32,0" : test == "redirect" ? "0,24,8" : "0,8,24";
    if (counts != wanted) throw new Exception($"{test}: {counts}, expected {wanted}");
    Console.WriteLine($"PLAN,{test},{plan.Field},{plan.Name},{plan.Reason},{counts},{mask?.ToString() ?? "-"}");
}
static void Check(IEnumerable<Diagnostic> diagnostics)
{
    var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length > 0) throw new Exception(string.Join("\n",errors.Select(d => d.ToString())));
}

// Compile each subset from changed *source*, never passing a mask to Discover.
// PLAN gives case, dependency, route, reason, scans, patches, replays, mask.
// Evidence bits: 1 Immutable, 2 ValueList, 4 Pure, 8 selector Range, 16 typed editor.
for (int mask = 31; mask >= 0; --mask)
{
    var input = source;
    if ((mask & 1)==0) input = input.Replace("[Immutable, ","[");
    if ((mask & 2)==0) input = input.Replace("Immutive.ValueCollections.ValueList","System.Collections.Generic.List")
        .Replace("=> rows.SetItem(index, next);","{ rows[index] = next; return rows; }");
    if ((mask & 4)==0) input = input.Replace("[Pure]","");
    // Keep the unrelated Station rule: invalid-station tests must still be rejected.
    if ((mask & 8)==0) input = input.Replace("[Range(0, 60000)] ","");
    if ((mask & 16)==0) input = input.Replace(", GenerateStructureSchema(\"batch\"), GenerateStructureEdits","");
    string name = mask switch
    {
        31 => "five", 30 => "no-immutable", 29 => "mutable", 27 => "no-pure",
        23 => "unbounded", 15 => "no-editor", _ => "mask" + mask
    };
    await Run(name,input,(mask & 7)!=7 ? "full" : (mask & 8)==0 ? "checked" : "delta",mask);
}

await Run("edge",source.Replace("60000","65536"),"delta");
await Run("over-edge",source.Replace("60000","65537"),"checked");
await Run("effect",source.Replace("[Pure]","public static int Offset; [Pure]")
    .Replace("(long)count * count","(long)count * count + Offset"),"full");
await Run("redirect",source.Replace("Penalty(row.Units)","Penalty(row.Station)"),"delta");
Console.WriteLine("PASS Composition: 32 evidence subsets + 4 controls, manual and full oracles, rejected and outside edits, overflow.");
