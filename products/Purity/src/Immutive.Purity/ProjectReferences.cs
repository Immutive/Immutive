using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    private Compilation? consumer;
    private int referenceDepth;
    private (string Path, string Reason) referenceFinding;

    // A workspace can supply a live CompilationReference. Recheck the actual
    // source from that snapshot, including the producer's choice of defaults.
    // Neither a marker nor a binary reference supplies a body to inspect.
    private bool CheckProjectReference(IOperation call, IMethodSymbol method)
    {
        if (method is not { IsStatic: true, IsVararg: false, RefKind: RefKind.None,
                MethodKind: MethodKind.Ordinary or MethodKind.PropertyGet, IsVirtual: false, IsAbstract: false,
                ContainingType.IsGenericType: false, DeclaredAccessibility: Accessibility.Public } ||
            SymbolEqualityComparer.Default.Equals(compilation.Assembly, method.ContainingAssembly) ||
            method.DeclaringSyntaxReferences is not { Length: 1 } declarations ||
            referenceDepth >= 3 || !HasStack() ||
            compilation.GetMetadataReference(method.ContainingAssembly) is not CompilationReference project ||
            project.Compilation is not { Language: LanguageNames.CSharp } source ||
            !SymbolEqualityComparer.Default.Equals(source.Assembly, method.ContainingAssembly) ||
            (!method.ReturnsVoid && !Scalar(method.ReturnType)) ||
            !method.Parameters.All(p => p.RefKind == RefKind.None && Scalar(p.Type)) ||
            method.IsGenericMethod && !method.TypeArguments.All(Scalar))
            return false;

        // A client can reference a different revision of a dependency with
        // exactly the same identity. Require the same live compilation at
        // both ends of each transitive edge, even if the source text matches.
        if (consumer != null && (consumer.GetMetadataReference(method.ContainingAssembly) is not CompilationReference direct ||
                                 !ReferenceEquals(direct.Compilation, source))) return false;
        // A closed scalar signature is only the call-site obligation. Recheck
        // the open body in the producer, where its parameter symbols belong.
        // The ordinary generic restrictions still apply. No delegate, opaque
        // input from the caller or unresolved type argument crosses the edge.
        if (method.IsGenericMethod) method = method.OriginalDefinition;
        var binding = contracts.Project(source);
        if (!binding.Policy.CheckReference(method)) return false;
        // Do not inherit assumptions or suppressions. Each edge consumes
        // the same caller's remaining operation and input budgets.
        var nested = new Inspection(source, token, binding.Policy, binding.NoAssumptions, _ => { })
        {
            consumer = consumer ?? compilation,
            referenceDepth = referenceDepth + 1,
            remaining = remaining,
            inputBudget = inputBudget,
            useBudget = useBudget
        };
        var site = call.Syntax.GetLocation();
        var result = nested.Check(method, declarations[0].GetSyntax(token).GetLocation());
        remaining = nested.remaining;
        inputBudget = nested.inputBudget;
        useBudget = nested.useBudget;
        // Preserve the chain as data. Inserting a formatted diagnostic into
        // another one would repeat its advice at every project boundary.
        if (result != null)
            Report(result.Descriptor, site, nested.referenceFinding.Reason, nested.referenceFinding.Path);
        return true;
    }
}
