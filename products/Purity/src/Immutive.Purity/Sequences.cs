using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;
using System.Reflection;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Resolve the framework definition, including the assembly. A source type
    // with the same namespace or an unrelated extension method is not a contract.
    private static readonly byte[] FrameworkToken = [0xb0, 0x3f, 0x5f, 0x7f, 0x11, 0xd5, 0x0a, 0x3a];

    private bool LibraryType(INamedTypeSymbol type, string assembly, string metadataName) =>
        LibraryType(compilation, type, assembly, metadataName);

    private static bool LibraryType(Compilation compilation, INamedTypeSymbol type, string assembly, string metadataName) =>
        type.ContainingAssembly is { } reference && reference.Identity.Name == assembly &&
        System.MemoryExtensions.SequenceEqual(reference.Identity.PublicKeyToken.AsSpan(), FrameworkToken) &&
        !SymbolEqualityComparer.Default.Equals(reference, compilation.Assembly) &&
        SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, compilation.GetTypeByMetadataName(metadataName));

    // Repeated checks of the exact same immutable container are common in
    // query guards, projections and materializers. Reuse its identity only.
    // Always recheck the element under the current input budget.
    private INamedTypeSymbol? lastArray;
    private INamedTypeSymbol? lastList;

    private bool ArrayType(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "ImmutableArray", TypeArguments.Length: 1 } array &&
        Container(array, "System.Collections.Immutable.ImmutableArray`1", ref lastArray);

    private bool ListType(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "ImmutableList", TypeArguments.Length: 1 } list &&
        Container(list, "System.Collections.Immutable.ImmutableList`1", ref lastList);

    private bool Container(INamedTypeSymbol type, string metadataName, ref INamedTypeSymbol? last)
    {
        if (!ReferenceEquals(type, last))
        {
            if (!LibraryType(type, "System.Collections.Immutable", metadataName)) return false;
            last = type;
        }
        return Value(type.TypeArguments[0]);
    }

    private bool Sequence(ITypeSymbol? type) => ArrayType(type) || ListType(type);

    private bool SequenceFlag(IPropertySymbol property) =>
        !property.IsStatic && property.Name is "IsDefault" or "IsDefaultOrEmpty" && ArrayType(property.ContainingType);

    private bool ListNullCheck(IBinaryOperation test) =>
        test is { OperatorMethod: null, OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals } &&
        (IsNullPair(test.LeftOperand, test.RightOperand) || IsNullPair(test.RightOperand, test.LeftOperand));

    private bool IsNullPair(IOperation source, IOperation other) =>
        other.ConstantValue is { HasValue: true, Value: null } &&
        source is IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsReference: true } cast &&
        ListType(cast.Operand.Type);

    private bool LinqOperator(IMethodSymbol method) => LinqOperator(compilation, method);

    internal static bool LinqOperator(Compilation compilation, IMethodSymbol method) =>
        method is { IsStatic: true, IsExtensionMethod: true, MethodKind: MethodKind.Ordinary,
                    Parameters.Length: 1 or 2 or 3, TypeArguments.Length: 0 or 1 or 2 } &&
        (LibraryType(compilation, method.ContainingType, "System.Linq", "System.Linq.Enumerable") ||
         LibraryType(compilation, method.ContainingType, "System.Collections.Immutable", "System.Linq.ImmutableArrayExtensions"));

    private bool Materializer(IMethodSymbol method)
    {
        if (!method.IsStatic || method.MethodKind != MethodKind.Ordinary ||
            method.Name is not ("ToImmutableArray" or "ToImmutableList" or "CreateRange")) return false;
        bool array = ArrayType(method.ReturnType);
        if (!array && !ListType(method.ReturnType) ||
            !LibraryType(method.ContainingType, "System.Collections.Immutable",
                array ? "System.Collections.Immutable.ImmutableArray" : "System.Collections.Immutable.ImmutableList")) return false;

        if (method.Parameters.Length == 1 && method.Arity == 1)
            return method.Parameters[0].Type.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T;
        // Only the two-argument projection overload. The other forms can
        // select a slice or invoke a callback with an extra state argument.
        return array && method.Name == "CreateRange" && method.Arity == 2 &&
            method.Parameters.Length == 2 && ArrayType(method.Parameters[0].Type) &&
            method.Parameters[1].Type is INamedTypeSymbol selector &&
            FrameworkType(selector.OriginalDefinition, "System.Func`2");
    }

    private bool InterceptedQuery(IInvocationOperation call) =>
        call.Syntax is InvocationExpressionSyntax invocation
            ? Model(invocation.SyntaxTree).GetInterceptorMethod(invocation, token) != null
            : !call.IsImplicit || call.Syntax is not (WhereClauseSyntax or SelectClauseSyntax);

    // Start at a terminal operation. An arbitrary iterator or a delegate
    // escaping the call can execute later, with different inputs.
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
        if (!Materializer(method) && !Reducer(method) &&
            !(method.Name is "Any" or "All" or "Count" or "LongCount" && LinqOperator(method))) return false;

        // Walk the chain iteratively, checking each bound call, including
        // named arguments. Do not strip casts or user-defined conversions.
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
            var source = QueryArgument(call, 0);
            if (source == null || call.Arguments.Length != call.TargetMethod.Parameters.Length)
            {
                Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "incomplete query");
                return true;
            }
            if (Reducer(call.TargetMethod)) VisitReducer(call, source, owner, depth);
            else if (call.Arguments.Length == 2) VisitQueryArgument(call, owner, depth);
            if (TryLiteralElements(source, owner, depth)) return true;
            if (source is IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsUserDefined: false } conversion &&
                conversion.Type?.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
                source = conversion.Operand;
            if (source is ITranslatedQueryOperation query) source = query.Operation;
            if (source is IInvocationOperation next &&
                next.TargetMethod.Name is "Where" or "Select" or "Take" or "Skip" or "Reverse" && LinqOperator(next.TargetMethod))
            {
                call = next;
                continue;
            }

            if (Sequence(source.Type))
                RequireInitialized(source);
            else
                Report(PurityAnalyzer.Unknown, source.Syntax.GetLocation(), "expected a verified ImmutableArray or ImmutableList source");
            Visit(source, owner, depth);
            return true;
        }
    }

    private static IOperation? QueryArgument(IInvocationOperation call, int ordinal)
    {
        foreach (var argument in call.Arguments)
            if (argument.Parameter?.Ordinal == ordinal) return argument.Value;
        return null;
    }

    private void VisitQueryArgument(IInvocationOperation call, IMethodSymbol owner, int depth)
    {
        var argument = QueryArgument(call, 1);
        if (call.TargetMethod.Name is "Take" or "Skip" && argument?.Type?.SpecialType == SpecialType.System_Int32)
            Visit(argument, owner, depth);
        else if (argument is IDelegateCreationOperation { Target: IAnonymousFunctionOperation { Symbol.Parameters.Length: 1 } inline })
            VisitLambda(inline, owner, depth);
        else
        {
            Report(PurityAnalyzer.Unknown, (argument ?? call).Syntax.GetLocation(), "use an inline one-parameter lambda or a supported count");
            if (argument != null) Visit(argument, owner, depth);
        }
    }

    // A successful factory or materialization returns initialized storage.
    // Still visit the operation itself, including all of its inputs.
    private bool InitializedResult(IOperation value) =>
        ProducesCollection(value) || value is IInvocationOperation call && Materializer(call.TargetMethod);

    private void RequireInitialized(IOperation source)
    {
        if (InitializedResult(source)) return;
        if (source is ILocalReferenceOperation local && StableInitializer(local.Local) is { } syntax &&
            Model(syntax.SyntaxTree).GetOperation(syntax, token) is IVariableInitializerOperation initializer &&
            InitializedResult(initializer.Value)) return;
        if (source is IPropertyReferenceOperation property &&
            limitedReads?.Contains(property) != true && !StoredProperty(property.Property))
        {
            Report(PurityAnalyzer.Unknown, source.Syntax.GetLocation(), "store the computed collection in a local before checking it");
            return;
        }

        bool Same(IOperation other) => SameSource(source, other);
        if (ArrayType(source.Type))
        {
            if (!Guards.IsInitialized(source, Same, SequenceFlag))
                Report(PurityAnalyzer.MayThrow, source.Syntax.GetLocation(), "default ImmutableArray (exclude IsDefault)");
        }
        else if (!Guards.IsNonNull(source, Same))
            Report(PurityAnalyzer.MayThrow, source.Syntax.GetLocation(), "null ImmutableList (exclude null)");
    }

    // Two reads of a stored member must refer to the same owner. A check
    // against orderA.Lines says nothing about orderB.Lines. Both projections
    // must identify actual storage. Computed getters are never recorded.
    private bool SameSource(IOperation source, IOperation other)
    {
        if (source is IMemberReferenceOperation { Instance: { } left } a &&
            other is IMemberReferenceOperation { Instance: { } right } b &&
            SymbolEqualityComparer.Default.Equals(a.Member, b.Member) &&
            (limitedReads?.Contains(a) == true && limitedReads.Contains(b) ||
             a.Member is IPropertySymbol p && StoredProperty(p) ||
             a.Member is IFieldSymbol { IsReadOnly: true } field && Row(field.ContainingType)))
            return SameReceiver(left, right);
        return SameReceiver(source, other);
    }

    private bool SameReceiver(IOperation source, IOperation other) => (source, other) switch
    {
        (IParameterReferenceOperation { Parameter.RefKind: RefKind.None } a, IParameterReferenceOperation b) =>
            SymbolEqualityComparer.Default.Equals(a.Parameter, b.Parameter),
        (ILocalReferenceOperation a, ILocalReferenceOperation b) =>
            SymbolEqualityComparer.Default.Equals(a.Local, b.Local) && StableInitializer(a.Local) != null,
        (IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance },
            IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }) =>
            !source.Syntax.Ancestors().OfType<ConstructorDeclarationSyntax>().Any(),
        _ => false
    };

    private IMethodSymbol? captureOwner;

    private bool ValueParameters(IMethodSymbol method)
    {
        foreach (var p in method.Parameters)
            if (p.RefKind != RefKind.None || !Value(p.Type)) return false;
        return true;
    }

    private void VisitLambda(IAnonymousFunctionOperation lambda, IMethodSymbol owner, int depth)
    {
        var method = lambda.Symbol;
        if ((method.MethodImplementationFlags & MethodImplAttributes.Synchronized) != 0)
            Report(PurityAnalyzer.Unknown, lambda.Syntax.GetLocation(), "implicit synchronization");
        if (contracts.Declared(method) is Selection.Impure or Selection.Conflict)
        {
            Report(PurityAnalyzer.Effect, lambda.Syntax.GetLocation(), "evaluates an [Impure] lambda");
            return;
        }
        if (method.IsAsync || method.RefKind != RefKind.None || !Input(method.ReturnType) ||
            !ValueParameters(method))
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
    // only for scalar parameters or locals that cannot be changed.
    private bool CapturedInput(IParameterReferenceOperation reference, IMethodSymbol owner) =>
        owner.MethodKind == MethodKind.AnonymousFunction && captureOwner?.MethodKind == MethodKind.Ordinary &&
        reference.Parameter.RefKind == RefKind.None && (Scalar(reference.Type) || CalendarOrId(reference.Type)) &&
        SymbolEqualityComparer.Default.Equals(reference.Parameter.ContainingSymbol, captureOwner) &&
        (SingleRead(reference) || ParameterFlow(reference) is { Succeeded: true } flow &&
            !flow.WrittenInside.Contains(reference.Parameter, SymbolEqualityComparer.Default));

    // The only textual use of a by-value scalar in a short expression body
    // cannot also assign to it or introduce a ref alias when that use is a
    // direct argument passed by value or a built-in binary operand. Compare
    // ValueText to include escaped identifiers. Fall back to Roslyn data flow
    // for all other cases, including helpers that use the input twice.
    private bool SingleRead(IParameterReferenceOperation reference)
    {
        if (reference.IsImplicit || reference.Syntax is not IdentifierNameSyntax name ||
            name.Identifier.ValueText != reference.Parameter.Name ||
            reference.Parent is not (IBinaryOperation { OperatorMethod: null } or
                IArgumentOperation { ArgumentKind: ArgumentKind.Explicit, IsImplicit: false,
                    Parameter.RefKind: RefKind.None, Syntax: ArgumentSyntax { RefKindKeyword.RawKind: 0 } }) ||
            reference.Parameter.ContainingSymbol.DeclaringSyntaxReferences is not { Length: 1 } declarations ||
            declarations[0].GetSyntax(token) is not MethodDeclarationSyntax { Body: null,
                ExpressionBody.Expression: { ContainsDiagnostics: false, ContainsDirectives: false, Span.Length: <= 512 } body } ||
            name.SyntaxTree != body.SyntaxTree || !body.Span.Contains(name.Span))
            return false;

        foreach (var part in body.DescendantTokens())
        {
            if (part.Parent is FromClauseSyntax or InterpolatedStringExpressionSyntax or MakeRefExpressionSyntax ||
                part.IsKind(SyntaxKind.IdentifierToken) && part.Span != name.Span && part.ValueText == reference.Parameter.Name)
                return false;
        }
        return true;
    }
}
