using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Check both the containing framework type and the result element. In
    // particular, Create(T[], int, int) must not match Create(T, T, T).
    private bool CollectionFactory(IMethodSymbol method) =>
        method is { Name: "Create", IsStatic: true, Arity: 1, MethodKind: MethodKind.Ordinary } &&
        (ArrayType(method.ReturnType) && LibraryType(method.ContainingType, "System.Collections.Immutable",
             "System.Collections.Immutable.ImmutableArray") ||
         ListType(method.ReturnType) && LibraryType(method.ContainingType, "System.Collections.Immutable",
             "System.Collections.Immutable.ImmutableList")) &&
        method.Parameters.All(p => p.RefKind == RefKind.None &&
            (p.IsParams || SymbolEqualityComparer.Default.Equals(p.Type, method.TypeArguments[0])));

    private bool CollectionCall(IInvocationOperation call)
    {
        var method = call.TargetMethod;
        if (call.Arguments.Length != method.Parameters.Length) return false;
        if (method.IsStatic) return CollectionFactory(method);
        // ImmutableList<T>.Reverse() shadows the LINQ extension. Its range
        // overload has additional bounds to check and remains unverified.
        return method.MethodKind == MethodKind.Ordinary && !method.IsGenericMethod && call.Instance != null &&
            (method.Name, method.Parameters.Length) is ("Add" or "AddRange", 1) or ("SetItem", 2) or ("Reverse", 0) &&
            SymbolEqualityComparer.Default.Equals(method.ReturnType, method.ContainingType) && Sequence(method.ReturnType);
    }

    // Recognition here only describes the result of a successful call.
    // Visit still checks the receiver, arguments, conversions and interception.
    private bool ProducesCollection(IOperation op) => op switch
    {
        IFieldReferenceOperation { Field: { Name: "Empty", IsStatic: true, IsReadOnly: true } field } =>
            Sequence(field.ContainingType) && SymbolEqualityComparer.Default.Equals(field.Type, field.ContainingType),
        IInvocationOperation call => CollectionCall(call),
        _ => Literal(op) is { ConstructMethod: { } builder } && CollectionFactory(builder)
    };

    private bool TryCollection(IOperation op, IMethodSymbol owner, int depth)
    {
        if (op is IPropertyReferenceOperation { Instance: { } source, Property: { IsStatic: false } property } read &&
            (property.IsIndexer && property.Parameters.Length == 1 && read.Arguments.Length == 1 &&
             property.Parameters[0].Type.SpecialType == SpecialType.System_Int32 ||
             property.Name is "Count" or "Length" or "IsEmpty") && Sequence(property.ContainingType))
        {
            RequireInitialized(source);
            if (property.IsIndexer) CheckIndex(read, source, read.Arguments[0].Value);
            Visit(source, owner, depth + 1);
            foreach (var argument in read.Arguments) Visit(argument, owner, depth + 1);
            return true;
        }

        if (!ProducesCollection(op)) return false;
        if (op is IInvocationOperation call)
        {
            if (InterceptedQuery(call))
                Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "intercepted collection operation");
            if (call.Instance is { } receiver)
            {
                RequireInitialized(receiver);
                if (call.TargetMethod.Name == "SetItem")
                {
                    var index = call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0);
                    if (index != null) CheckIndex(call, receiver, index.Value);
                }
                Visit(receiver, owner, depth + 1);
            }
            foreach (var argument in call.Arguments)
            {
                if (argument.Parameter?.IsParams == true || call.TargetMethod.Name == "AddRange")
                    VisitRange(argument, owner, depth + 1);
                else
                    Visit(argument, owner, depth + 1);
            }
        }
        else if (Literal(op) is { } literal)
            VisitElements(literal, owner, depth);
        return true;
    }

    private void VisitRange(IArgumentOperation argument, IMethodSymbol owner, int depth)
    {
        // Expanded params use an implicit array in older C# and a collection
        // expression targeting ReadOnlySpan<T> in newer compilers. Never grant
        // the same contract to an array or span supplied by the caller.
        var value = argument.Value;
        if (argument is { IsImplicit: true, ArgumentKind: ArgumentKind.ParamArray } &&
            value is IArrayCreationOperation { IsImplicit: true, Initializer: { } items })
        {
            foreach (var item in items.ElementValues)
            {
                if (remaining < 0) break;
                Visit(item, owner, depth + 1);
            }
            return;
        }
        if (TryLiteralElements(value, owner, depth)) return;
        if (value is IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsUserDefined: false } conversion)
            value = conversion.Operand;
        if (Sequence(value.Type))
            RequireInitialized(value);
        else
            Report(PurityAnalyzer.Unknown, value.Syntax.GetLocation(), "expected inline elements or a verified immutable collection");
        Visit(value, owner, depth);
    }

    private static ICollectionExpressionOperation? Literal(IOperation op) => op switch
    {
        ICollectionExpressionOperation literal => literal,
        IConversionOperation { OperatorMethod: null, Conversion.IsUserDefined: false,
            Operand: ICollectionExpressionOperation literal } when SymbolEqualityComparer.Default.Equals(op.Type, literal.Type) =>
            literal,
        _ => null
    };

    // Only used for a verified framework consumer, which immediately copies
    // or enumerates this literal. Do not accept user-defined collection builders.
    private bool TryLiteralElements(IOperation expression, IMethodSymbol owner, int depth)
    {
        if (Literal(expression) is not { ConstructMethod: null, Type: INamedTypeSymbol { TypeArguments.Length: 1 } type } literal ||
            !Value(type.TypeArguments[0]) ||
            type.OriginalDefinition.SpecialType != SpecialType.System_Collections_Generic_IEnumerable_T &&
            !FrameworkType(type.OriginalDefinition, "System.ReadOnlySpan`1")) return false;
        VisitElements(literal, owner, depth);
        return true;
    }

    private void VisitElements(ICollectionExpressionOperation literal, IMethodSymbol owner, int depth)
    {
        foreach (var item in literal.Elements)
        {
            if (remaining < 0) break;
            if (item is ISpreadOperation spread)
            {
                if (Sequence(spread.Operand.Type) &&
                    (spread.ElementConversion.IsIdentity || spread.ElementConversion.IsNumeric))
                    RequireInitialized(spread.Operand);
                else
                    Report(PurityAnalyzer.Unknown, spread.Syntax.GetLocation(), "unverified spread source or element conversion");
                Visit(spread.Operand, owner, depth + 1);
            }
            else
                Visit(item, owner, depth + 1);
        }
    }

    private void CheckIndex(IOperation access, IOperation receiver, IOperation index)
    {
        if (index.ConstantValue.Value is int position && position >= 0)
        {
            if (position == 0 && Guards.IsInitialized(receiver, other => SameSource(receiver, other),
                p => p.Name is "IsEmpty" or "IsDefaultOrEmpty" && Sequence(p.ContainingType))) return;
            if (ContainsElement(receiver, position)) return;
            if (receiver is IInvocationOperation build && CollectionCall(build))
            {
                if (build.TargetMethod.Name == "Add" && position == 0) return;
                if (build.TargetMethod.Name == "Create")
                {
                    if (build.Arguments.Length == 1 && build.Arguments[0] is { Parameter.IsParams: true } items)
                    {
                        if (ContainsElement(items.Value, position) ||
                            items is { ArgumentKind: ArgumentKind.ParamArray, Value: IArrayCreationOperation
                                { IsImplicit: true, Initializer: { } elements } } && position < elements.ElementValues.Length)
                            return;
                    }
                    else if (position < build.Arguments.Length) return;
                }
            }
        }
        if (!BoundedIndex(access, receiver, index))
            Report(PurityAnalyzer.MayThrow, access.Syntax.GetLocation(), "collection index may be out of range");
    }

    private bool ContainsElement(IOperation value, int position) =>
        Literal(value) is { } literal && literal.Elements.Length <= remaining &&
        literal.Elements.Count(e => e is not ISpreadOperation) > position;
}
