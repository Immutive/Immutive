using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.ValueCollections.Analyzers;

/// <summary>Detects built-in reference equality where a value collection is statically identifiable.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ValueCollectionEqualityAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "VC001";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Reference equality on a value collection",
        "Operator '{0}' uses reference equality for a value collection; use object.Equals for value equality or ReferenceEquals for intentional identity comparison",
        "Immutive.ValueCollections",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Immutive.ValueCollections implements content equality, but built-in reference equality does not call Equals. Null comparisons and user-defined operators are not reported.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var marker = start.Compilation.GetTypeByMetadataName("Immutive.ValueCollections.IValueCollection`1");
            if (marker is null) return;
            start.RegisterOperationAction(c => Analyze(c, marker), OperationKind.Binary);
        });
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
        if (IsNullable(type))
            return IsCollectionType(((INamedTypeSymbol)type).TypeArguments[0], marker);
        if (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, marker)) return true;
        foreach (var iface in type.AllInterfaces)
            if (SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, marker)) return true;
        if (type is ITypeParameterSymbol parameter)
        {
            // Type parameters can be exposed through constraint chains.
            // Guard against cycles in incomplete or erroneous source.
            var pending = new Stack<ITypeParameterSymbol>();
            var seen = new HashSet<ITypeParameterSymbol>(SymbolEqualityComparer.Default);
            pending.Push(parameter);
            while (pending.Count != 0)
            {
                var current = pending.Pop();
                if (!seen.Add(current)) continue;
                foreach (var constraint in current.ConstraintTypes)
                {
                    if (constraint is ITypeParameterSymbol nested)
                        pending.Push(nested);
                    else if (IsCollectionType(constraint, marker))
                        return true;
                }
            }
        }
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
            if (operand is IConversionOperation conversion && CanUnwrap(conversion))
            {
                operand = conversion.Operand;
                continue;
            }
            return false;
        }
    }

    private static bool IsNullable(ITypeSymbol? type)
        => type is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    private static bool CanUnwrap(IConversionOperation conversion)
        => conversion.OperatorMethod is null &&
            (conversion.Conversion.IsIdentity || conversion.Conversion.IsReference || conversion.IsImplicit ||
             conversion.GetConversion().IsBoxing);
}
