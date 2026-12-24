using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Collections.Immutable;

namespace Research;

// Unlike a generator, an analyzer sees the final compilation including peer-generated partials.
// This check detects accidental extra contributions. It cannot authenticate source or enforce CLR policy.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ShapeAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule = new("POC104", "Unexpected generated shape",
        "{0} requires one source declaration and one generated adapter. Interned classes also need a private constructor.",
        "Research", DiagnosticSeverity.Error, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterSymbolAction(c =>
        {
            var t = (INamedTypeSymbol)c.Symbol;
            bool forced = InternGenerator.Has(t, "Interned");
            if (!forced && !InternGenerator.Has(t, "Internable")) return;
            var adapter = c.Compilation.GetTypeByMetadataName("Interning.IInternable`1");
            if (t.DeclaringSyntaxReferences.Length != 2 || !t.IsSealed ||
                !t.Interfaces.Any(i => SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, adapter) &&
                    SymbolEqualityComparer.Default.Equals(i.TypeArguments[0], t)) ||
                forced && (t.IsRecord || t.InstanceConstructors is not
                    [{ DeclaredAccessibility: Accessibility.Private, IsImplicitlyDeclared: false }]))
                c.ReportDiagnostic(Diagnostic.Create(Rule, t.Locations.First(), t.Name));
        }, SymbolKind.NamedType);
    }
}
