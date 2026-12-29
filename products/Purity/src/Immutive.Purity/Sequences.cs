using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Resolve the framework definition, including the assembly. A source type
    // with the same namespace or an unrelated extension method is not a contract.
    private static readonly byte[] FrameworkToken = [0xb0, 0x3f, 0x5f, 0x7f, 0x11, 0xd5, 0x0a, 0x3a];

    private bool LibraryType(INamedTypeSymbol type, string assembly, string metadataName) =>
        type.ContainingAssembly is { } reference && reference.Identity.Name == assembly &&
        reference.Identity.PublicKeyToken.SequenceEqual(FrameworkToken) &&
        !SymbolEqualityComparer.Default.Equals(reference, compilation.Assembly) &&
        SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, compilation.GetTypeByMetadataName(metadataName));

    private bool Sequence(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "ImmutableArray", TypeArguments.Length: 1 } array &&
        LibraryType(array, "System.Collections.Immutable", "System.Collections.Immutable.ImmutableArray`1") &&
        (Scalar(array.TypeArguments[0]) || Row(array.TypeArguments[0]));

    private bool SequenceFlag(IPropertySymbol property) =>
        !property.IsStatic && property.Name is "IsDefault" or "IsDefaultOrEmpty" && Sequence(property.ContainingType);

    private bool LinqOperator(IMethodSymbol method) =>
        method is { IsStatic: true, IsExtensionMethod: true, MethodKind: MethodKind.Ordinary,
                    Parameters.Length: 1 or 2, TypeArguments.Length: 1 or 2 } &&
        (LibraryType(method.ContainingType, "System.Linq", "System.Linq.Enumerable") ||
         LibraryType(method.ContainingType, "System.Collections.Immutable", "System.Linq.ImmutableArrayExtensions"));

    private bool InterceptedQuery(IInvocationOperation call) =>
        call.Syntax is not InvocationExpressionSyntax invocation ||
        compilation.GetSemanticModel(invocation.SyntaxTree).GetInterceptorMethod(invocation, token) != null;

    // Start only at a terminal operation. Never infer purity for an escaping
    // delegate, an arbitrary enumerable, or a deferred query passed elsewhere.
    private bool TrySequence(IInvocationOperation call, IMethodSymbol owner, int depth)
    {
        var method = call.TargetMethod;
        if (method.MethodKind == MethodKind.DelegateInvoke &&
            call.Instance is IDelegateCreationOperation { Target: IAnonymousFunctionOperation lambda } &&
            method.ContainingType.Name == "Func" &&
            FrameworkType(method.ContainingType.OriginalDefinition, "System." + method.ContainingType.MetadataName))
        {
            if (InterceptedQuery(call)) return false;
            VisitLambda(lambda, owner, depth + 1);
            foreach (var argument in call.Arguments)
                Visit(argument, owner, depth + 1);
            return true;
        }
        if (method.Name is not ("Any" or "All" or "Count" or "LongCount") || !LinqOperator(method))
            return false;

        // Work back through a contiguous Where/Select chain. Explicit casts
        // and arbitrary implementations of IEnumerable may run user code.
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (--remaining < 0 || ++depth >= 128)
            {
                Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "query analysis limit reached");
                return true;
            }
            if (InterceptedQuery(call))
                Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "intercepted query");
            var source = call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value;
            if (source == null || call.Arguments.Length != call.TargetMethod.Parameters.Length)
            {
                Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "incomplete query");
                return true;
            }
            if (call.Arguments.Length == 2)
            {
                var filter = call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 1)?.Value;
                if (filter is IDelegateCreationOperation { Target: IAnonymousFunctionOperation { Symbol.Parameters.Length: 1 } inline })
                    VisitLambda(inline, owner, depth);
                else
                {
                    Report(PurityAnalyzer.Unknown, (filter ?? call).Syntax.GetLocation(), "use an inline one-parameter lambda");
                    if (filter != null) Visit(filter, owner, depth);
                }
            }
            if (source is IInvocationOperation next && next.TargetMethod.Name is "Where" or "Select" && LinqOperator(next.TargetMethod))
            {
                call = next;
                continue;
            }
            if (source is IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsUserDefined: false } conversion)
                source = conversion.Operand;
            if (Sequence(source.Type) && QuerySource(source) is { } symbol)
            {
                if (!Guards.IsInitialized(source,
                    other => SymbolEqualityComparer.Default.Equals(symbol, QuerySource(other)), SequenceFlag))
                    Report(PurityAnalyzer.MayThrow, source.Syntax.GetLocation(), "default ImmutableArray (exclude IsDefault)");
            }
            else
                Report(PurityAnalyzer.Unknown, source.Syntax.GetLocation(), "use an ImmutableArray parameter or stored member as the query source");
            Visit(source, owner, depth);
            return true;
        }
    }

    // Repeated access to the same field or automatic property on this
    // is stable. A custom getter could compute a different sequence.
    private ISymbol? QuerySource(IOperation value) => value switch
    {
        IParameterReferenceOperation { Parameter.RefKind: RefKind.None } p => p.Parameter,
        IPropertyReferenceOperation { Instance: IInstanceReferenceOperation } p when StoredProperty(p.Property) => p.Property,
        IFieldReferenceOperation { Instance: IInstanceReferenceOperation, Field.IsReadOnly: true } f
            when Row(f.Field.ContainingType) => f.Field,
        _ => null
    };

    private IMethodSymbol? captureOwner;

    private void VisitLambda(IAnonymousFunctionOperation lambda, IMethodSymbol owner, int depth)
    {
        var method = lambda.Symbol;
        if (contracts.Declared(method) is Selection.Impure or Selection.Conflict)
        {
            Report(PurityAnalyzer.Effect, lambda.Syntax.GetLocation(), "evaluates an [Impure] lambda");
            return;
        }
        if (method.IsAsync || method.RefKind != RefKind.None || !Scalar(method.ReturnType) ||
            method.Parameters.Any(p => p.RefKind != RefKind.None || !(Scalar(p.Type) || Row(p.Type))))
        {
            Report(PurityAnalyzer.Unknown, lambda.Syntax.GetLocation(), "unsupported lambda signature");
            return;
        }

        var previous = captureOwner;
        captureOwner = owner;
        Visit(lambda.Body, method, depth);
        captureOwner = previous;
    }

    // A closure is admissible only during an immediate evaluation, and then
    // only for scalar parameters of its caller which aren't assigned anywhere.
    private bool CapturedInput(IParameterReferenceOperation reference, IMethodSymbol owner) =>
        owner.MethodKind == MethodKind.AnonymousFunction && captureOwner?.MethodKind == MethodKind.Ordinary &&
        reference.Parameter.RefKind == RefKind.None && Scalar(reference.Type) &&
        SymbolEqualityComparer.Default.Equals(reference.Parameter.ContainingSymbol, captureOwner) &&
        ParameterFlow(reference) is { Succeeded: true } flow &&
        !flow.WrittenInside.Contains(reference.Parameter, SymbolEqualityComparer.Default);
}
