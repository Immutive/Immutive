using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.ValueCollections.Analyzers;

/// <summary>Detects built-in reference comparisons and discarded value collection updates or creations, including implicit Add calls in initializers.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ValueCollectionEqualityAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "VC001";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Reference equality on a value collection",
        "Operator '{0}' uses reference equality for a value collection; use object.Equals for value equality or explicitly compare collection identities with ReferenceEquals",
        "Immutive.ValueCollections",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Immutive.ValueCollections implements content equality, but built-in reference equality, including tuple element comparisons, does not call Equals. Null comparisons and user-defined operators are not reported.");

    private static readonly DiagnosticDescriptor IgnoredUpdateRule = new(
        "VC002",
        "Ignored immutable collection update",
        "The result of '{0}' is not used; {1}",
        "Immutive.ValueCollections",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Immutable updates return a snapshot and do not change the receiver. Explicit discards are permitted.");

    private static readonly DiagnosticDescriptor IgnoredCreationRule = new(
        "VC003",
        "Ignored collection or builder creation",
        "The result of '{0}' is not used; retain the returned collection or builder",
        "Immutive.ValueCollections",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Snapshot construction and conversion do not change the logical contents of the source. Explicit discards are permitted.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule, IgnoredUpdateRule, IgnoredCreationRule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var marker = start.Compilation.GetTypeByMetadataName("Immutive.ValueCollections.IValueCollection`1");
            if (marker is null) return;
            start.RegisterOperationAction(c => Analyze(c, marker), OperationKind.Binary);
            start.RegisterOperationAction(c => AnalyzeTuple(c, marker), OperationKind.TupleBinary);
            start.RegisterOperationAction(c => AnalyzeIgnoredResult(c, marker), OperationKind.Invocation);
        });
    }

    private static void AnalyzeIgnoredResult(OperationAnalysisContext context, INamedTypeSymbol marker)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod;
        var declaration = method.ReducedFrom ?? method;
        // Follow the final result of a?.Items?.Add(x), never a call whose
        // result is consumed as the receiver of a later conditional access.
        IOperation result = invocation;
        while (result.Parent is IConditionalAccessOperation conditional &&
               ReferenceEquals(conditional.WhenNotNull, result))
            result = conditional;
        // A collection initializer calls Add for each element and discards its
        // return value even if the initialized object itself is retained.
        var initializer = invocation.IsImplicit && method.Name == "Add" &&
            invocation.Parent is IObjectOrCollectionInitializerOperation;
        if (!initializer && result.Parent is not IExpressionStatementOperation) return;
        if (!SymbolEqualityComparer.Default.Equals(declaration.ContainingAssembly, marker.ContainingAssembly))
            return;
        foreach (var parameter in declaration.Parameters)
            if (parameter.RefKind != RefKind.None) return;

        if (IsCreationMethod(declaration, method.ReturnType, marker))
        {
            context.ReportDiagnostic(Diagnostic.Create(IgnoredCreationRule, result.Syntax.GetLocation(), method.Name));
            return;
        }
        if (!IsCollectionType(method.ReturnType, marker)) return;
        // Include the library's own pure-update extension contracts, not arbitrary
        // extension methods or factory/ownership-transfer methods.
        if (declaration.IsExtensionMethod)
        {
            if (declaration.Parameters.Length == 0 ||
                !IsCollectionType(declaration.Parameters[0].Type, marker))
                return;
        }
        else if (declaration.IsStatic || !IsCollectionType(declaration.ContainingType, marker))
            return;
        if (method.Name is not ("Add" or "AddRange" or "Insert" or "InsertRange" or
            "Remove" or "RemoveAll" or "RemoveRange" or "RemoveAt" or "SetItem" or
            "SetItems" or "Replace" or "Clear" or "Union" or "Intersect" or "Except" or
            "SymmetricExcept" or "Push" or "Pop" or "Enqueue" or "Dequeue" or
            "AddFirst" or "AddLast" or "RemoveFirst" or "RemoveLast" or "RemoveKey" or
            "PushRange" or "EnqueueRange" or "Update"))
            return;
        var guidance = initializer
            ? "a collection initializer discards each new snapshot. Pass the items to the constructor or keep the result of Add"
            : "retain the returned collection snapshot";
        context.ReportDiagnostic(Diagnostic.Create(IgnoredUpdateRule, invocation.Syntax.GetLocation(), method.Name, guidance));
    }

    private static bool IsCreationMethod(IMethodSymbol declaration, ITypeSymbol returnType, INamedTypeSymbol marker)
    {
        var owner = declaration.ContainingType;
        if (!SymbolEqualityComparer.Default.Equals(owner.ContainingNamespace, marker.ContainingNamespace))
            return false;
        if (!declaration.IsStatic)
            return IsBuilderType(owner, marker) && IsCollectionType(returnType, marker) &&
                declaration.Name is "Build" or "ToValueList" or "ToValueArray";
        if (owner.Name is "ValueCollectionFactories" or "SpecializedFactories")
            return IsCollectionType(returnType, marker) && declaration.Name.StartsWith("Create", System.StringComparison.Ordinal);
        if (owner.Name == "ValueMultiSet" && declaration.Name is "Create" or "CreateInterface")
            return IsCollectionType(returnType, marker);
        if (!declaration.IsExtensionMethod || owner.Name is not ("ValueCollectionExtensions" or "SpecializedExtensions" or
            "ValueLookup" or "ValueMultiSet" or "ValueBufferExtensions"))
            return false;
        if (declaration.Name == "ToBuilder") return IsBuilderType(returnType, marker);
        return IsCollectionType(returnType, marker) && declaration.Name is
            "ToValueArray" or "ToValueList" or "ToValueStack" or "ToValueQueue" or
            "ToValueSet" or "ToValueHashSet" or "ToValueSortedSet" or "ToValueFrozenSet" or
            "ToValueDictionary" or "ToValueHashDictionary" or "ToValueSortedDictionary" or
            "ToValueSortedArrayDictionary" or "ToValueFrozenDictionary" or "ToValueOrderedDictionary" or
            "ToValueDeque" or "ToValueMultiMap" or "ToValuePriorityQueue" or
            "ToValueLookup" or "ToValueMultiSet" or "SelectToValueArray";
    }

    private static bool IsBuilderType(ITypeSymbol type, INamedTypeSymbol marker)
        => type is INamedTypeSymbol named &&
            SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, marker.ContainingAssembly) &&
            SymbolEqualityComparer.Default.Equals(named.ContainingNamespace, marker.ContainingNamespace) &&
            named.Name is "ValueListBuilder" or "ValueSetBuilder" or "ValueDictionaryBuilder" or
                "ValueOrderedDictionaryBuilder" or "ValueStackBuilder" or "ValueQueueBuilder" or
                "ValueDequeBuilder" or "ValueMultiMapBuilder" or "ValuePriorityQueueBuilder" or
                "ValueLookupBuilder" or "ValueMultiSetBuilder";

    private static void AnalyzeTuple(OperationAnalysisContext context, INamedTypeSymbol marker)
    {
        var tuple = (ITupleBinaryOperation)context.Operation;
        if (tuple.OperatorKind is not (BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals)
            || tuple.Type?.SpecialType != SpecialType.System_Boolean)
            return;

        if (TupleComparisonAnalysis.UsesReferenceEquality(tuple, marker, context.CancellationToken)
            && tuple.Syntax is BinaryExpressionSyntax syntax)
            context.ReportDiagnostic(Diagnostic.Create(Rule, syntax.OperatorToken.GetLocation(),
                syntax.OperatorToken.Text));
    }

    private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol marker)
    {
        var binary = (IBinaryOperation)context.Operation;
        if (binary.OperatorKind is not (BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals)
            || binary.OperatorMethod is not null
            || binary.IsLifted
            || binary.Type?.SpecialType != SpecialType.System_Boolean
            || binary.LeftOperand.Type?.TypeKind == TypeKind.Dynamic
            || binary.RightOperand.Type?.TypeKind == TypeKind.Dynamic)
            return;

        if (IsNull(binary.LeftOperand) || IsNull(binary.RightOperand))
            return;

        if (!IsCollection(binary.LeftOperand, marker) && !IsCollection(binary.RightOperand, marker))
            return;

        if (binary.Syntax is BinaryExpressionSyntax syntax)
            context.ReportDiagnostic(Diagnostic.Create(Rule, syntax.OperatorToken.GetLocation(),
                syntax.OperatorToken.Text));
    }

    internal static bool IsCollection(IOperation operand, INamedTypeSymbol marker)
    {
        // The implicit conversion to object or a common interface must not
        // hide the statically known type. A box also retains the collection
        // value, while a user-defined conversion can produce a different value.
        while (true)
        {
            if (IsCollectionType(operand.Type, marker)) return true;
            if (operand is IConversionOperation conversion && CanUnwrap(conversion))
            {
                operand = conversion.Operand;
                continue;
            }
            return false;
        }
    }

    internal static bool IsCollectionType(ITypeSymbol? type, INamedTypeSymbol marker)
    {
        if (type is null || type.TypeKind == TypeKind.Error) return false;
        if (IsDirectCollectionType(type, marker)) return true;
        if (type is not ITypeParameterSymbol && !IsNullable(type)) return false;

        // Nullable types and generic constraints share one traversal so that
        // incomplete editor source cannot create a recursive constraint cycle.
        var pending = new Stack<ITypeSymbol>();
        var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        pending.Push(type);
        while (pending.Count != 0)
        {
            var current = pending.Pop();
            if (!seen.Add(current) || current.TypeKind == TypeKind.Error) continue;
            if (IsDirectCollectionType(current, marker)) return true;
            if (IsNullable(current))
                pending.Push(((INamedTypeSymbol)current).TypeArguments[0]);
            if (current is ITypeParameterSymbol parameter)
            {
                foreach (var constraint in parameter.ConstraintTypes)
                    pending.Push(constraint);
            }
        }
        return false;
    }

    private static bool IsDirectCollectionType(ITypeSymbol type, INamedTypeSymbol marker)
    {
        if (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, marker)) return true;
        foreach (var iface in type.AllInterfaces)
            if (SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, marker)) return true;
        return false;
    }

    internal static bool IsNull(IOperation operand)
    {
        while (true)
        {
            if (operand.ConstantValue.HasValue && operand.ConstantValue.Value is null) return true;
            if (operand is IDefaultValueOperation &&
                (operand.Type?.IsReferenceType == true || IsNullable(operand.Type))) return true;
            if (operand is IObjectCreationOperation creation && creation.Arguments.IsEmpty &&
                IsNullable(creation.Type)) return true;
            if (operand is IConversionOperation conversion && CanUnwrapNull(conversion))
            {
                operand = conversion.Operand;
                continue;
            }
            return false;
        }
    }

    private static bool IsNullable(ITypeSymbol? type)
        => type is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    private static bool CanUnwrapNull(IConversionOperation conversion)
        => CanUnwrap(conversion) ||
            (conversion.OperatorMethod is null && IsNullable(conversion.Operand.Type) && IsNullable(conversion.Type)
             && conversion.GetConversion().IsNullable);

    private static bool CanUnwrap(IConversionOperation conversion)
        => conversion.OperatorMethod is null &&
            (conversion.Conversion.IsIdentity || conversion.Conversion.IsReference || conversion.IsImplicit ||
             conversion.GetConversion().IsBoxing);
}
