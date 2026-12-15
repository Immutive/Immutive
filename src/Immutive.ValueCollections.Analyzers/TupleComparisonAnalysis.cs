using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Immutive.ValueCollections.Analyzers;

/// <summary>Checks the scalar comparisons selected by C# tuple equality.</summary>
internal static class TupleComparisonAnalysis
{
    internal static bool UsesReferenceEquality(ITupleBinaryOperation operation, INamedTypeSymbol marker,
        CancellationToken cancellationToken)
    {
        var model = operation.SemanticModel;
        if (model is null || operation.Syntax is not BinaryExpressionSyntax syntax)
            return false;

        var pending = new Stack<(Operand Left, Operand Right)>();
        pending.Push((Operand.FromOperation(operation.LeftOperand, model),
            Operand.FromOperation(operation.RightOperand, model)));

        while (pending.Count != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pair = pending.Pop();
            if (pair.Left.Expression is null || pair.Right.Expression is null
                || pair.Left.IsNull || pair.Right.IsNull)
                continue;

            var leftTuple = TupleType(pair.Left.Type);
            var rightTuple = TupleType(pair.Right.Type);
            int leftCount = pair.Left.Literal?.Elements.Length ?? leftTuple?.TupleElements.Length ?? 0;
            int rightCount = pair.Right.Literal?.Elements.Length ?? rightTuple?.TupleElements.Length ?? 0;
            if (leftCount != 0 || rightCount != 0)
            {
                if (leftCount != rightCount)
                    continue; // An incomplete or invalid tuple comparison has no safe scalar projection.
                for (int index = leftCount - 1; index >= 0; index--)
                    pending.Push((pair.Left.ElementAt(index, leftTuple, model),
                        pair.Right.ElementAt(index, rightTuple, model)));
                continue;
            }

            if (!pair.Left.IsCollection(marker) && !pair.Right.IsCollection(marker))
                continue;

            // The compiler, rather than a scan of methods or type names, selects the
            // operator and its parameter types. This also works in field initializers.
            var comparison = SyntaxFactory.BinaryExpression(syntax.Kind(),
                SyntaxFactory.ParenthesizedExpression(pair.Left.Expression),
                SyntaxFactory.ParenthesizedExpression(pair.Right.Expression));
            var info = model.GetSpeculativeSymbolInfo(syntax.SpanStart, comparison,
                SpeculativeBindingOption.BindAsExpression);
            if (info.Symbol is not IMethodSymbol selected || selected.MethodKind != MethodKind.BuiltinOperator
                || selected.Parameters.Length != 2 || selected.ReturnType.SpecialType != SpecialType.System_Boolean
                || !IsReferenceParameter(selected.Parameters[0].Type)
                || !IsReferenceParameter(selected.Parameters[1].Type))
                continue;

            if ((pair.Left.IsCollection(marker) && PreservesValue(pair.Left.Type, selected.Parameters[0].Type, model))
                || (pair.Right.IsCollection(marker) && PreservesValue(pair.Right.Type, selected.Parameters[1].Type, model)))
                return true;
        }
        return false;
    }

    private static bool IsReferenceParameter(ITypeSymbol type)
        => type.IsReferenceType && type.SpecialType != SpecialType.System_String && type.TypeKind != TypeKind.Delegate;

    private static bool PreservesValue(ITypeSymbol? source, ITypeSymbol destination, SemanticModel model)
    {
        if (source is null) return false;
        var conversion = model.Compilation.ClassifyConversion(source, destination);
        return conversion.Exists && !conversion.IsUserDefined;
    }

    private static bool PreservesOrigin(ITypeSymbol? source, ITypeSymbol destination, SemanticModel model)
    {
        if (source is null || source.TypeKind == TypeKind.Error || destination.TypeKind == TypeKind.Error)
            return false;
        var conversion = model.Compilation.ClassifyConversion(source, destination);
        if (!conversion.Exists || conversion.IsUserDefined) return false;
        if (conversion.IsIdentity || conversion.IsReference || conversion.IsBoxing) return true;

        // Tuple conversions can contain user-defined element conversions. Keep the
        // container so that each element is checked separately when it is projected.
        var sourceTuple = TupleType(source);
        var destinationTuple = TupleType(destination);
        if (sourceTuple is not null && destinationTuple is not null)
            return sourceTuple.TupleElements.Length == destinationTuple.TupleElements.Length;

        var sourceValue = IsNullable(source) ? ((INamedTypeSymbol)source).TypeArguments[0] : source;
        var destinationValue = IsNullable(destination) ? ((INamedTypeSymbol)destination).TypeArguments[0] : destination;
        return conversion.IsNullable && SymbolEqualityComparer.Default.Equals(sourceValue, destinationValue);
    }

    private static bool PreservesNullableNull(ITypeSymbol? source, ITypeSymbol destination, SemanticModel model)
    {
        if (source is null || !IsNullable(source) || !IsNullable(destination)) return false;
        var conversion = model.Compilation.ClassifyConversion(source, destination);
        return conversion.Exists && !conversion.IsUserDefined;
    }

    private static bool IsNullable(ITypeSymbol? type)
        => type is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    private static INamedTypeSymbol? TupleType(ITypeSymbol? type)
    {
        if (IsNullable(type)) type = ((INamedTypeSymbol)type!).TypeArguments[0];
        return type is INamedTypeSymbol { IsTupleType: true } tuple ? tuple : null;
    }

    private readonly struct Operand
    {
        private Operand(ExpressionSyntax expression, ITypeSymbol? type, IOperation? operation,
            ITupleOperation? literal, bool isNull, bool isDefaultTuple, OperandOrigin? origin = null)
        {
            Expression = expression;
            Type = type;
            Operation = operation;
            Literal = literal;
            IsNull = isNull;
            IsDefaultTuple = isDefaultTuple;
            Origin = origin;
        }

        internal ExpressionSyntax? Expression { get; }
        internal ITypeSymbol? Type { get; }
        private IOperation? Operation { get; }
        internal ITupleOperation? Literal { get; }
        internal bool IsNull { get; }
        private bool IsDefaultTuple { get; }
        private OperandOrigin? Origin { get; }

        internal static Operand FromOperation(IOperation operation, SemanticModel model)
        {
            if (operation.Syntax is not ExpressionSyntax expression || expression.ContainsDiagnostics)
                return default;
            while (expression is ParenthesizedExpressionSyntax parenthesized)
                expression = parenthesized.Expression;
            var type = model.GetTypeInfo(expression).Type ?? operation.Type;
            IOperation unwrapped = operation;
            while (unwrapped is IConversionOperation { IsImplicit: true, OperatorMethod: null } conversion)
                unwrapped = conversion.Operand;
            var literal = unwrapped is ITupleOperation tuple && expression is TupleExpressionSyntax ? tuple : null;
            bool isDefaultTuple = TupleType(type) is not null && !IsNullable(type)
                && (unwrapped is IDefaultValueOperation
                    || unwrapped is IObjectCreationOperation { Arguments.Length: 0, Initializer: null });
            return new Operand(expression, type, operation, literal,
                ValueCollectionEqualityAnalyzer.IsNull(operation), isDefaultTuple);
        }

        internal Operand ElementAt(int index, INamedTypeSymbol? tupleType, SemanticModel model)
        {
            if (Literal is not null)
                return FromOperation(Literal.Elements[index], model);

            if (tupleType is null || index >= tupleType.TupleElements.Length || Expression is null)
                return default;
            var elementType = tupleType.TupleElements[index].Type;
            if (IsDefaultTuple)
            {
                var typeSyntax = SyntaxFactory.ParseTypeName(elementType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
                return new Operand(SyntaxFactory.DefaultExpression(typeSyntax), elementType, null, null,
                    elementType.IsReferenceType || IsNullable(elementType), TupleType(elementType) is not null);
            }

            ExpressionSyntax target = SyntaxFactory.ParenthesizedExpression(Expression);
            if (IsNullable(Type))
                target = SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, target,
                    SyntaxFactory.IdentifierName("Value"));
            var member = SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, target,
                SyntaxFactory.IdentifierName("Item" + (index + 1).ToString(CultureInfo.InvariantCulture)));
            if (IsConstructedElementNull(index, elementType))
                return new Operand(member, elementType, null, null, true, false);
            if (TryGetOrigin(model, out var origin))
            {
                if (origin.IsNull)
                    return new Operand(member, elementType, null, null, true, false);
                var sourceElement = origin.ElementAt(index, TupleType(origin.Type), model);
                // A standard nullable conversion can change the underlying numeric
                // or enum value while still preserving null. Keep that fact separate
                // from collection provenance; a user-defined conversion can create a value.
                if (sourceElement.IsNull && PreservesNullableNull(sourceElement.Type, elementType, model))
                    return new Operand(member, elementType, null, null, true, false);
                if (sourceElement.Expression is not null &&
                    (PreservesOrigin(sourceElement.Type, elementType, model)
                        || (sourceElement.Type is null && sourceElement.IsNull
                            && (elementType.IsReferenceType || IsNullable(elementType)))))
                    return new Operand(member, elementType, null, null, sourceElement.IsNull, false,
                        new OperandOrigin(sourceElement));
            }
            return new Operand(member, elementType, null, null, false, false);
        }

        internal bool IsCollection(INamedTypeSymbol marker)
        {
            var current = this;
            while (true)
            {
                if (ValueCollectionEqualityAnalyzer.IsCollectionType(current.Type, marker)
                    || (current.Operation is not null && ValueCollectionEqualityAnalyzer.IsCollection(current.Operation, marker)))
                    return true;
                if (current.Origin is null) return false;
                current = current.Origin.Value;
            }
        }

        private bool IsConstructedElementNull(int index, ITypeSymbol elementType)
        {
            // ValueTuple constructors store their arguments in ItemN fields. Only
            // inspect direct fields; Rest and arbitrary object data flow are not inferred.
            if (index >= 7 || (!elementType.IsReferenceType && !IsNullable(elementType))) return false;
            var operation = Operation;
            while (operation is IConversionOperation { IsImplicit: true, OperatorMethod: null } conversion)
                operation = conversion.Operand;
            if (operation is not IObjectCreationOperation { Type: INamedTypeSymbol { IsTupleType: true } } creation)
                return false;

            bool isNull = creation.Arguments.IsEmpty;
            foreach (var argument in creation.Arguments)
                if (argument.Parameter?.Ordinal == index)
                    isNull = ValueCollectionEqualityAnalyzer.IsNull(argument.Value);

            if (creation.Initializer is not null)
            {
                string name = "Item" + (index + 1).ToString(CultureInfo.InvariantCulture);
                foreach (var initializer in creation.Initializer.Initializers)
                    if (initializer is ISimpleAssignmentOperation { Target: IFieldReferenceOperation field } assignment
                        && (field.Field.CorrespondingTupleField ?? field.Field).Name == name)
                        isNull = ValueCollectionEqualityAnalyzer.IsNull(assignment.Value);
            }
            return isNull;
        }

        private bool TryGetOrigin(SemanticModel model, out Operand origin)
        {
            if (Origin is not null)
            {
                origin = Origin.Value;
                return true;
            }

            var operation = Operation;
            // Ignore the surrounding operator's implicit conversions: Expression and
            // Type describe the source expression that will be speculatively bound.
            while (operation is IConversionOperation { IsImplicit: true, OperatorMethod: null } implicitConversion
                && !SymbolEqualityComparer.Default.Equals(operation.Type, Type))
                operation = implicitConversion.Operand;
            if (operation is IConversionOperation { OperatorMethod: null } conversion
                && TupleType(Type) is not null && TupleType(conversion.Operand.Type) is not null)
            {
                origin = FromOperation(conversion.Operand, model);
                return origin.Expression is not null && Type is not null && PreservesOrigin(origin.Type, Type, model);
            }
            origin = default;
            return false;
        }
    }

    private sealed class OperandOrigin
    {
        internal OperandOrigin(Operand value) => Value = value;
        internal Operand Value { get; }
    }
}
