using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Compare trusted analyzer builds on 128 pre-bound roots. Compilation setup,
// generator work, analyzer driver overhead and delegate setup are outside the timer.
if (args.Length != 3) throw new ArgumentException("Supply the Order folder and two trusted analyzer assemblies");
var folder = args[0];
var framework = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or
        "System.Linq.dll" or "System.Collections.Immutable.dll" or "System.Collections.dll")
    .Select(p => MetadataReference.CreateFromFile(p));
var assemblies = args.Skip(1).Select((path, i) =>
    new AssemblyLoadContext(i.ToString()).LoadFromAssemblyPath(Path.GetFullPath(path))).ToArray();
var trees = Directory.GetFiles(folder, "Order*.cs").Order().Select(f =>
    CSharpSyntaxTree.ParseText(File.ReadAllText(f), path: Path.GetFileName(f))).ToArray();
if (trees.Length != 128) throw new InvalidOperationException("Expected 128 callers");
var original = File.ReadAllText(Path.Combine(folder, "Adjuster.cs"));
var helper = CSharpSyntaxTree.ParseText(original, path: "Adjuster.cs");
var input = CSharpCompilation.Create("Orders", trees.Append(helper).Append(
    CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(folder, "Line.cs")))).Append(
    CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(folder, "Selection.cs")))),
    framework, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var generator = (IIncrementalGenerator)Activator.CreateInstance(
    assemblies[0].GetType("Immutive.Purity.MarkerGenerator", true)!)!;
CSharpGeneratorDriver.Create(generator).RunGeneratorsAndUpdateCompilation(input, out var output, out var errors);
if (!errors.IsEmpty) throw new InvalidOperationException("Generator failed");
using var proc = Process.GetCurrentProcess();
var rows = new List<object>();
foreach (bool clock in new[] { true, false })
{
    var replacement = CSharpSyntaxTree.ParseText(clock ?
        original.Replace("n + delta", "n + System.Environment.TickCount") : original, path: helper.FilePath);
    var compilation = output.ReplaceSyntaxTree(helper, replacement);
    if (compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
        throw new InvalidOperationException("Invalid compilation");
    var roots = trees.Select(tree =>
    {
        var model = compilation.GetSemanticModel(tree);
        var decl = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        return (model, symbol: model.GetDeclaredSymbol(decl)!, site: decl.Identifier.GetLocation());
    }).ToArray();
    var checks = assemblies.Select(assembly => Create(compilation, assembly)).ToArray();
    for (int i = -4; i < 12; i++)
        for (int j = 0; j < 2; j++)
        {
            int k = (i + j) & 1;
            var before = proc.TotalProcessorTime;
            long start = GC.GetAllocatedBytesForCurrentThread();
            var t = Stopwatch.GetTimestamp();
            int n = 0;
            for (int count = 0; count < 6; count++)
                foreach (var (model, symbol, site) in roots)
                {
                    var result = checks[k](model, symbol, site);
                    if (clock ? result?.Id != "PURE001" || result.Location.SourceTree != model.SyntaxTree ||
                        result.AdditionalLocations[0].SourceTree != replacement : result != null)
                        throw new InvalidOperationException("Unexpected caller finding or source location");
                    n++;
                }
            var elapsed = Stopwatch.GetElapsedTime(t);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            var cpu = proc.TotalProcessorTime - before;
            if (i >= 0) rows.Add(new { clock, i, k, n, bytes, cpu_ms = cpu.TotalMilliseconds, ms = elapsed.TotalMilliseconds });
        }
}
Console.WriteLine(JsonSerializer.Serialize(rows));

// Bind each build's internal entry point once. Recreate the policy per
// compilation and the inspection per caller, just like the analyzer.
static Func<SemanticModel, IMethodSymbol, Location, Diagnostic?> Create(Compilation compilation, Assembly assembly)
{
    Type TypeOf(string name) => assembly.GetType("Immutive.Purity." + name, true)!;
    var marker = compilation.Assembly.GetTypeByMetadataName("Immutive.Purity.PureAttribute")!;
    var policy = Activator.CreateInstance(TypeOf("Contracts"), compilation.Assembly, marker)!;
    var assumptions = TypeOf("Assumptions").GetMethod("Read")!.Invoke(null, [compilation, policy, CancellationToken.None])!;
    var model = Expression.Parameter(typeof(SemanticModel));
    var symbol = Expression.Parameter(typeof(IMethodSymbol));
    var site = Expression.Parameter(typeof(Location));
    var type = TypeOf("Inspection");
    Action<Diagnostic> report = _ => throw new InvalidOperationException("Unexpected assumption");
    var check = Expression.New(type.GetConstructors().Single(), Expression.Constant(compilation, typeof(Compilation)),
        Expression.Constant(CancellationToken.None), Expression.Constant(policy), Expression.Constant(assumptions),
        Expression.Constant(report), model);
    return Expression.Lambda<Func<SemanticModel, IMethodSymbol, Location, Diagnostic?>>(
        Expression.Call(check, type.GetMethod("Check")!, symbol, site), model, symbol, site).Compile();
}
