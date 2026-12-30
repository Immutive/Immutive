using Microsoft.CodeAnalysis.Diagnostics;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Diagnostics;

using Immutive.Immutability;
var source = """
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Immutive.Immutability;
[Immutable] sealed record Good(int Id,string Name);
[Immutable] sealed record Nested(Good Item);
[Immutable] sealed record ArrayCase(int[] Data);
[Immutable] sealed record ListCase(List<int> Data);
[Immutable] sealed record View(IReadOnlyList<int> Data);
[Immutable] sealed record Safe(ImmutableArray<Good> Items);
[Immutable] sealed record Unsafe(ImmutableArray<List<int>> Items);
[Immutable] sealed class Setter { public int X {get;set;} }
[Immutable] sealed class Cache { private int cache; public int Get()=>++cache; }
[Immutable] sealed record Unknown<T>(T Data);
[Immutable] sealed record External(Uri Data);
[Immutable] sealed record Link(Link Next, int Value);
[Immutable] class Open {}
[Immutable] sealed class Child : Open {}
[Immutable] sealed record Transit(ListCase Data);
""";
var refs=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
    .Select(path=>MetadataReference.CreateFromFile(path));
var compilation=CSharpCompilation.Create("Examples",[CSharpSyntaxTree.ParseText(source)],refs,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
compilation=Generate(compilation);
var analyzer = new ImmutabilityAnalyzer();
var cases = new Dictionary<string,int>{
    ["Good"]=0,["Nested"]=0,["ArrayCase"]=2,["ListCase"]=2,["View"]=1,
    ["Safe"]=0,["Unsafe"]=2,["Setter"]=2,["Cache"]=2,["Unknown"]=1,
    ["External"]=1,["Link"]=0,["Open"]=1,["Child"]=1,["Transit"]=2};
await Verify(compilation,cases);
await DefaultContracts.Check(compilation.RemoveAllSyntaxTrees(), analyzer);

var packets = Generate(compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(CSharpSyntaxTree.ParseText("""
using System.Collections.Generic;
using System.Collections.Immutable;
using Immutive.Immutability;
[Immutable] sealed record Scalars(byte B, sbyte S, short I16, ushort U16, uint U32, ulong U64, char Symbol, float Ratio);
[Immutable] sealed record Packet(ImmutableArray<byte> Payload);
[Immutable] sealed record WritablePacket(byte[] Payload);
[Immutable] sealed record Segments(ImmutableArray<byte[]> Payload);
[Immutable] sealed record ExternalPacket(ImmutableArray<IReadOnlyList<byte>> Payload);
""")));
await Verify(packets, new()
{
    ["Scalars"] = 0, ["Packet"] = 0, ["WritablePacket"] = 2, ["Segments"] = 2, ["ExternalPacket"] = 1
});

foreach(var file in new[]{"Legacy","Orders","Shipment","Stock","ShippingNotice"})
{
    var text=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,file+".txt"));
    if(file=="Stock") text=text.Split("internal static class StockExample")[0];
    if(file=="Shipment") text=text.Split("[GenerateStructureSchema(\"deliveries\")")[0];
    if(file is "Shipment" or "Stock" or "ShippingNotice")
    {
        text=text.Replace("using Immutive.StructuralView;","").Replace("internal sealed ","public sealed ");
        var tree=CSharpSyntaxTree.ParseText(text).GetRoot();
        text=tree.RemoveNodes(tree.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.AttributeListSyntax>(),
            SyntaxRemoveOptions.KeepExteriorTrivia)!.ToFullString();
    }
    var real=compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(CSharpSyntaxTree.ParseText(
        "global using System; global using System.Collections.Generic;\n"+text.Replace("public sealed ", "[global::Immutive.Immutability.Immutable] public sealed ")));
    real=Generate(real);
    await Verify(real,file switch {
        "Legacy"=>new(){["Order"]=0,["Line"]=0},
        "Shipment"=>new(){["Shipment"]=0,["Parcel"]=0,["DeliveryWindow"]=0,["Label"]=0,["Dispatch"]=0,["Depot"]=0,["Product"]=0,["DeliveryOptions"]=0},
        "Stock"=>new(){["Stock"]=2,["Product"]=0},
        "ShippingNotice"=>new(){["ShippingNotice"]=0},
        _=>new(){["Order"]=1,["Line"]=0,["ShippingOptions"]=0}
    });
}

foreach (var (input, expected) in CollectionContracts.Groups(compilation.RemoveAllSyntaxTrees()))
    await Verify(Generate(input), expected);

// Check the guide's repair, a tie, compiler-generated fields and a higher-priority
// cause in another file. Diagnostics must still point at the annotated type.
var models = CSharpSyntaxTree.ParseText("""
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using Immutive.Immutability;
    [Immutable] sealed record Team(double[] Targets);
    [Immutable] sealed record Job(ImmutableArray<Team> Teams);
    [Immutable] sealed record FrozenTeam(ImmutableArray<double> Targets);
    [Immutable] sealed record FrozenJob(ImmutableArray<FrozenTeam> Teams);
    [Immutable] sealed class Captured(double[] targets) { public double First => targets[0]; }
    [Immutable] sealed record TwoArrays(byte[] Left, int[] Right);
    [Immutable] sealed partial class Split { public IReadOnlyList<int> View { get; } }
    """, path: "Models.cs");
var part = CSharpSyntaxTree.ParseText("sealed partial class Split { public byte[] Data { get; } }", path: "Part.cs");
await Verify(Generate(compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(models, part)), new()
{
    ["Team"] = 2, ["Job"] = 2, ["FrozenTeam"] = 0, ["FrozenJob"] = 0,
    ["Captured"] = 2, ["TwoArrays"] = 2, ["Split"] = 2
});

await EditingContracts.Check(compilation.RemoveAllSyntaxTrees(), analyzer);

async Task Verify(CSharpCompilation c, Dictionary<string,int> expected)
{
    // Ask Roslyn for compiler and analyzer diagnostics in a single pass.
    var start=Stopwatch.GetTimestamp();
    var all = await c.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(analyzer)).GetAllDiagnosticsAsync();
    foreach (var error in all.Where(d => d.Severity == DiagnosticSeverity.Error))
        throw new Exception(error.ToString());
    // Compiler warnings are permitted in these examples. Keep unexpected analyzer diagnostics.
    var diagnostics = all.Where(d => !d.Descriptor.CustomTags.Contains(WellKnownDiagnosticTags.Compiler)).ToImmutableArray();
    foreach(var d in diagnostics)
    {
        Console.WriteLine(d);
        if(d.Id is not ("IMM001" or "IMM002") || !d.Location.IsInSource) throw new Exception(d.ToString());
        var identifier = d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan);
        if (!d.GetMessage().StartsWith(identifier + " ", StringComparison.Ordinal)) throw new Exception(d.ToString());
        if (identifier == "Split" && d.Location.SourceTree != c.SyntaxTrees.First()) throw new Exception(d.ToString());
        var cause = identifier switch
        {
            "Segments" => ".Payload<T> (array byte[])",
            "BadKey" => ".Items<TKey> (array int[])",
            "BadValue" => ".Items<TValue><T> (array int[])",
            "Cycle" => ".Data (array int[])",
            "UncheckedCycle" => ".Data (unverified type Uri)",
            "OuterUnknown" => ".Data<T> (unverified type Uri)",
            "InnerArray" => ".Data<U> (array int[])",
            "LimitAndArray" => ".Items (array int[])",
            "ShallowAlias" => ".Alias<T> (array byte[])",
            "AtLimit" => ".Data" + string.Concat(Enumerable.Repeat("<T>", 63)) + " (depth limit 64)",
            "Overflow" => ".Root.Root" + string.Concat(Enumerable.Repeat(".B", 11)) + " (type limit 4096)",
            "Expanding" => string.Concat(Enumerable.Repeat(".Next", 64)) + " (depth limit 64)",
            "HigherPriority" => ".Buffer (array byte[])",
            "AliasedList" => ".Items (mutable collection List<int>)",
            "AliasedDictionary" => ".Items (mutable collection Dictionary<int, int>)",
            "OtherArray" => ".Items<T> (array byte[])",
            "LocalList" or "OtherList" => ".Items (unverified type List<int>)",
            "DifferentAssembly" => ".Items (unverified type ImmutableList<int>)",
            "Team" => ".Targets (array double[])",
            "Job" => ".Teams<T>.Targets (array double[])",
            "Captured" => ".targets (writable captured parameter)",
            "TwoArrays" => ".Left (array byte[])",
            "Split" => ".Data (array byte[])",
            _ => null
        };
        if (cause is not null && !d.GetMessage().EndsWith(" at " + identifier + cause, StringComparison.Ordinal))
            throw new Exception($"Expected {identifier}{cause}, got {d}");
    }
    var names=c.SyntaxTrees.First().GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>()
        .Select(t=>t.Identifier.ValueText).ToHashSet();
    foreach(var (name,state) in expected)
    {
        if(!names.Contains(name)) throw new Exception(name);
        var actual=diagnostics.SingleOrDefault(d=>d.GetMessage().StartsWith(name+" ", StringComparison.Ordinal));
        var expectedId = state switch { 0 => null, 1 => "IMM002", 2 => "IMM001", _ => throw new Exception(name) };
        if (actual?.Id != expectedId)
            throw new Exception($"{name}: expected {expectedId ?? "no warning"}, got {actual?.Id ?? "no warning"}");
    }
    if(diagnostics.Length!=expected.Values.Count(x=>x!=0)) throw new Exception();
    Console.WriteLine($"PASS {Environment.Version} types={expected.Count} diagnostics={diagnostics.Length} elapsed={Stopwatch.GetElapsedTime(start)}");
}


static CSharpCompilation Generate(CSharpCompilation input)
{
    var driver = CSharpGeneratorDriver.Create(new MarkerGenerator());
    driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
    if (diagnostics.Length > 0)
        throw new Exception("Marker generation failed: " + string.Join(", ", diagnostics));
    foreach (var name in new[] { "ImmutableAttribute", "AssumeImmutableAttribute",
        "ModelContracts.ByDefaultAttribute", "ModelContracts.MutableAttribute" })
        if (output.Assembly.GetTypeByMetadataName("Immutive.Immutability." + name) is not
            { DeclaredAccessibility: Accessibility.Internal, IsSealed: true })
            throw new Exception($"Expected an internal sealed {name} in the consuming assembly");
    return (CSharpCompilation)output;
}
