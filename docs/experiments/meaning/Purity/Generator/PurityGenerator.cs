using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

[Generator]
public sealed class PurityGenerator : IIncrementalGenerator
{
    internal static readonly DiagnosticDescriptor Unknown = new("PURE001", "Purity not established",
        "{0}", "Purity", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Partial = new("PURE002", "Pure, potentially partial",
        "{0} may throw, preserve the order of evaluation", "Purity", DiagnosticSeverity.Info, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(c => c.AddSource("Pure.g.cs", """
            [global::System.AttributeUsage(global::System.AttributeTargets.Method)]
            internal sealed class PureAttribute : global::System.Attribute { }
            """));
        var targets = context.SyntaxProvider.ForAttributeWithMetadataName("PureAttribute",
            static (_, _) => true, static (c, _) => c);
        context.RegisterSourceOutput(targets, static (c, target) =>
        {
            var location = target.TargetNode.GetLocation();
            if (target.TargetNode is not MethodDeclarationSyntax || target.TargetSymbol is not IMethodSymbol method)
            {
                c.ReportDiagnostic(Diagnostic.Create(Unknown, location, "Expected a static method"));
                return;
            }
            var proof = new Proof(target.SemanticModel.Compilation);
            proof.Inspect(method);
            if (proof.Rejection != null)
                c.ReportDiagnostic(Diagnostic.Create(Unknown, location, proof.Rejection));
            else if (proof.MayThrow)
                c.ReportDiagnostic(Diagnostic.Create(Partial, location, method.Name));
        });
    }
}
