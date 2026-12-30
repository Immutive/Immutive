using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Collections.Immutable;

// The shadow compilation contains original expressions but no opt-in changes to
// application code. Both analyzers must also flag their deliberately bad controls.
internal static class Inspect
{
    internal static (bool Frozen, bool Pure, string Report) Check(Compilation app, SyntaxTree model,
        IEnumerable<MethodDeclarationSyntax> rules, string minutes, string cost)
    {
        var text = $$"""
            using Immutive.Purity;
            using Immutive.Immutability;
            [Immutable] public sealed record MutableControl(int[] Values);
            public static class Rejected
            {
                public static int rate;
                [Pure] public static int Hidden() => rate;
            }
            public static class Rules
            {
                [Pure] public static decimal? Cost(decimal output, decimal energy, decimal price) => {{cost}};
                [Pure] public static int Minutes(int Start, int End, int BreakMinutes) => {{minutes}};
                {{string.Join("\n", rules.Select(m => "[Pure] " + m.WithAttributeLists(default).ToString()))}}
            }
            """;
        var rows = model.GetRoot().DescendantNodes().OfType<RecordDeclarationSyntax>()
            .Where(r => r.Identifier.Text is "Draft" || r.Identifier.Text.EndsWith("Row", StringComparison.Ordinal)).ToArray();
        var originals = string.Join("\n", rows.Select(x => x.ToString()));
        var tree = CSharpSyntaxTree.ParseText(text, path:"Control.cs");
        var records = CSharpSyntaxTree.ParseText("""
            using System.Collections.Immutable;
            using Immutive.Immutability;
            using Immutive.StructuralView;
            namespace FactorySimulator;
            """ + "\n" + originals, path:"Records.cs");
        var input = CSharpCompilation.Create("Probe", [tree,records], app.References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new Immutive.Purity.MarkerGenerator().AsSourceGenerator(),
            new Immutive.Immutability.MarkerGenerator().AsSourceGenerator())
            .RunGeneratorsAndUpdateCompilation(input, out var target, out var gen);
        var errors = gen.Concat(target.GetDiagnostics()).Where(d=>d.Severity==DiagnosticSeverity.Error).ToArray();
        if (errors.Length>0) return (false,false, "probe failed: "+string.Join(" ", errors.Select(e=>e.ToString())));
        var diagnostics = target.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(
            new Immutive.Purity.PurityAnalyzer(), new Immutive.Immutability.ImmutabilityAnalyzer()))
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        string Name(Diagnostic d) => d.Location.SourceTree?.GetRoot().FindNode(d.Location.SourceSpan)
            .AncestorsAndSelf().OfType<MemberDeclarationSyntax>().Select(m=>m switch {
                MethodDeclarationSyntax x => x.Identifier.Text, RecordDeclarationSyntax x => x.Identifier.Text,
                _=>"other" }).FirstOrDefault() ?? "unknown";
        var codes = diagnostics.Select(d => Name(d)+"/"+d.Id).Order().ToArray();
        bool live = codes.Contains("Hidden/PURE001") && codes.Contains("MutableControl/IMM001") &&
            codes.Contains("Cost/PURE002") && !codes.Any(x=>x.StartsWith("unknown/"));
        bool frozen = live && rows.Length==8 && rows.All(r=>target.GetTypeByMetadataName("FactorySimulator."+r.Identifier.Text)!
            .GetAttributes().Any(a=>a.AttributeClass?.ToDisplayString()=="Immutive.Immutability.ImmutableAttribute")) &&
            diagnostics.All(d=>d.Location.SourceTree!=records);
        bool pure = live && codes.All(c=>c is "Hidden/PURE001" or "MutableControl/IMM001" or "Cost/PURE002");
        return (frozen, pure, string.Join(" ",codes) + (live ? "" : string.Join(",",diagnostics.Select(d=>d.GetMessage()))));
    }
}
