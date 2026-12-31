using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Collections.Immutable;
using System.Linq;

namespace Immutive.Interning.Generator;

// A generator cannot see peer generators' output. Check the final compilation too.
// This catches accidental contributions, not a deliberately forged or disabled analyzer.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ShapeAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Unexpected = new(
        "INTERN002", "Unexpected interning implementation",
        "'{0}' requires one [Internable] source record and its generated adapter. Remove additional partials and manual implementations.",
        "Interning", DiagnosticSeverity.Error, isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Unexpected];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(start =>
        {
            var adapter = start.Compilation.GetTypeByMetadataName("Immutive.Interning.IInternable`1");
            if (adapter is null) return;
            start.RegisterSymbolAction(c =>
            {
                var type = (INamedTypeSymbol)c.Symbol;
                var contracts = type.AllInterfaces.Where(i =>
                    SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, adapter)).ToArray();
                if (contracts.Length == 0) return; // Unsupported source is reported by the generator.
                if (contracts.Length != 1 || !SymbolEqualityComparer.Default.Equals(contracts[0].TypeArguments[0], type) ||
                    !type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == InternGenerator.Marker) ||
                    type.DeclaringSyntaxReferences.Length != 2 ||
                    type.DeclaringSyntaxReferences.Count(r => r.SyntaxTree.GetText(c.CancellationToken)
                        .Lines[0].ToString() == Emitter.Header) != 1)
                    c.ReportDiagnostic(Diagnostic.Create(Unexpected, type.Locations.First(), type.Name));
            }, SymbolKind.NamedType);
        });
    }
}
