using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

if (args is ["census", var root])
{
    var paths = Console.In.ReadToEnd().Split('\0', StringSplitOptions.RemoveEmptyEntries);
    if (paths.Length == 0) throw new ArgumentException("Expected git ls-files -z on stdin");
    Census.Run(root, paths);
    return;
}
if (args is not ["bits", var path]) throw new ArgumentException("Expected bits <InspectionRuntime.Common.cs>");
// This experiment is for one fixed production source file, not for
// arbitrary user programs or assemblies. Review scope before changing the pin.
var original = File.ReadAllText(path).ReplaceLineEndings("\n");
if (Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
    System.Text.Encoding.UTF8.GetBytes(original))) != "974fc5e00b0b908e8dbafa413e79282e840514c1fb3fcfe05b520a3b093f35f8")
    throw new InvalidOperationException("Inspect the new fixture before extending the comparison");
var refs = new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) };
var globals = CSharpSyntaxTree.ParseText("global using System.Collections.Generic;");
foreach (var (name, code) in new[] {
    ("original", original), ("wrong-bit", Change("bits & unchecked", "bits | unchecked")),
    ("wrong-state", Change("bits &= bits - 1", "bits &= bits - 2")),
    ("wrong-check", Change("unchecked(0UL", "checked(0UL")),
    ("wrong-store", Change("bits &= bits - 1", "bits &= unchecked(bits - 1)"))
})
foreach (bool overflow in new[] { false, true })
{
    var tree = CSharpSyntaxTree.ParseText(code, path: path);
    var c = CSharpCompilation.Create("Subject", [globals, tree], refs,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel: OptimizationLevel.Release, checkOverflow: overflow));
    using var stream = new MemoryStream();
    var result = c.Emit(stream);
    if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics));
    if (name == "original")
    {
        const string key = "Immutive.StructuralView.Engine.InspectionRuntime.TakeLowestBit";
        foreach (var session in new[] { new Immutive.SemanticsAnalysis.AnalysisSession(c),
            new Immutive.SemanticsAnalysis.AnalysisSession(implementation: stream.ToArray()) })
        {
            var baseline = session.Analyze(key);
            if (baseline.Complete) throw new Exception("Revisit the baseline for UInt64");
            Console.Error.WriteLine($"Checked={overflow}, baseline Unknown: {baseline.Reason}");
        }
    }
    var syntax = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
        .Single(m => m.Identifier.ValueText == "TakeLowestBit");
    var model = c.GetSemanticModel(tree);
    var method = model.GetDeclaredSymbol(syntax)!;
    if (!method.IsStatic || method.ReturnType.SpecialType != SpecialType.System_UInt64 ||
        method.RefKind != RefKind.None ||
        method.Parameters is not [{ Type.SpecialType: SpecialType.System_UInt64, RefKind: RefKind.Ref }] ||
        method.ContainingType.ToDisplayString() != "Immutive.StructuralView.Engine.InspectionRuntime")
        throw new InvalidOperationException("signature changed");
    var body = ((IMethodBodyOperation)model.GetOperation(syntax)!).BlockBody!;
    stream.Position = 0;
    using var pe = new PEReader(stream);
    var md = pe.GetMetadataReader();
    var def = md.MethodDefinitions.Select(md.GetMethodDefinition).Single(m => md.GetString(m.Name) == method.Name);
    if (md.MethodDefinitions.Select(md.GetMethodDefinition).Any(m => md.GetString(m.Name) == ".cctor"))
        throw new InvalidOperationException("unexpected initializer");
    var il = pe.GetMethodBody(def.RelativeVirtualAddress);
    if (!il.ExceptionRegions.IsEmpty) throw new InvalidOperationException("unexpected EH");
    foreach (var origin in new[] { "source", "IL" })
    {
        var state = new Cell();
        if (origin == "source") state.FromSource(body);
        else state.FromIl(il.GetILReader());
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { name, overflow, origin, exits = state.Exits }));
    }
}

string Change(string before, string after) =>
    original.Split(before).Length == 2 ? original.Replace(before, after) : throw new Exception("mutant site changed");
