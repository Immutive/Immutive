using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    private bool checkingReference;

    // A workspace can supply a live CompilationReference. Recheck the actual
    // source from that snapshot, never a success flag on a marker. A command
    // line build using just metadata has no source proof and remains unknown.
    private bool CheckProjectReference(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        if (checkingReference || method is not { IsStatic: true, IsGenericMethod: false,
                MethodKind: MethodKind.Ordinary, IsVirtual: false, IsAbstract: false,
                ContainingType.IsGenericType: false, DeclaredAccessibility: Accessibility.Public } ||
            method.DeclaringSyntaxReferences.Length != 1 ||
            SymbolEqualityComparer.Default.Equals(compilation.Assembly, method.ContainingAssembly) ||
            compilation.GetMetadataReference(method.ContainingAssembly) is not CompilationReference project ||
            project.Compilation is not { Language: LanguageNames.CSharp } source ||
            !SymbolEqualityComparer.Default.Equals(source.Assembly, method.ContainingAssembly) ||
            !Scalar(method.ReturnType) || !method.Parameters.All(p => Scalar(p.Type)) ||
            source.Assembly.GetTypeByMetadataName("Immutive.Purity.PureAttribute") is not { } marker)
            return false;

        var policy = new Contracts(source.Assembly, marker);
        if (policy.Declared(method) != Selection.Pure || policy.Boundary(method)) return false;
        // Do not inherit a producer's external assumptions, suppressions or
        // additional project references. Share the caller's remaining budget.
        var nested = new Inspection(source, token, policy, Assumptions.None(policy), _ => { })
        {
            checkingReference = true,
            remaining = remaining,
            inputBudget = inputBudget
        };
        var site = call.Syntax.GetLocation();
        var result = nested.Check(method, method.DeclaringSyntaxReferences[0].GetSyntax(token).GetLocation());
        remaining = nested.remaining;
        inputBudget = nested.inputBudget;
        if (result != null)
            Report(result.Descriptor, site, "referenced project: " + result.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
        return true;
    }
}
