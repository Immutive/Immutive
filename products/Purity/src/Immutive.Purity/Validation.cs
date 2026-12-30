using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Only the framework's built-in length and indexer. Keep visiting the
    // subject and index expressions, including conversions and nested calls.
    private bool TryValidation(IOperation operation, IMethodSymbol owner)
    {
        if (operation is IConversionOperation conversion)
            return ValidationConversion(conversion, owner);
        if (operation is IInvocationOperation call)
        {
            if (!ValidationCall(call, owner)) return false;
            if (InterceptedQuery(call))
                Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "intercepted validation call");
            return true;
        }
        switch (operation)
        {
            case IThrowOperation { Exception: { } exception } when DirectException(exception):
                Report(PurityAnalyzer.MayThrow, operation.Syntax.GetLocation(), "explicit throw");
                return true;
            case IObjectCreationOperation { Parent: IThrowOperation or IConversionOperation { Parent: IThrowOperation } }
                creation when DirectException(creation):
                return true;
            case IBinaryOperation comparison when TypeComparison(comparison):
            case ITypeOfOperation { Parent: IBinaryOperation parent } when TypeComparison(parent):
                return true;
            case IPropertyReferenceOperation property:
                return ValidateProperty(property);
            case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.PatternInput,
                Parent: IPropertyReferenceOperation { Parent: IPropertySubpatternOperation part } }:
                return TextLength(part);
            case IImplicitIndexerReferenceOperation or IUnaryOperation or
                IRecursivePatternOperation or IPropertySubpatternOperation:
                return ValidateText(operation);
            case ILoopOperation or IBranchOperation or IIncrementOrDecrementOperation:
                return ValidateLoop(operation, owner);
            default:
                return false;
        }
    }

    private bool ValidationConversion(IConversionOperation operation, IMethodSymbol owner)
    {
        switch (operation)
        {
            case IConversionOperation { Parent: IThrowOperation } cast when DirectException(cast):
                return true;
            // Only the actualValue argument of the exact framework constructor
            // admits boxing. Its operand stays in the ordinary traversal.
            case IConversionOperation { Parent: IArgumentOperation { Parameter.Ordinal: 1,
                    Parent: IObjectCreationOperation range } } box when BoxedScalar(box) && RangeException(range):
                return true;
            case IConversionOperation { Parent: IArgumentOperation { Parameter: { Ordinal: 0 } parameter,
                Parent: IInvocationOperation guard } } convert when
                NullGuard(guard) && (GuardConversion(convert) || BoundGuardValue(convert, owner) != null) ||
                GuardConversion(convert) && convert.Operand.Type?.SpecialType == SpecialType.System_String &&
                    GuardParameter(parameter, guard.TargetMethod):
                return true;
            default:
                return false;
        }
    }

    private bool ValidateProperty(IPropertyReferenceOperation read)
    {
        if (read is { Instance: { } text, Property: { IsIndexer: true,
                ContainingType.SpecialType: SpecialType.System_String }, Arguments.Length: 1 })
        {
            CheckTextPosition(read, text, read.Arguments[0].Value);
            return true;
        }
        if (read.Parent is IPropertySubpatternOperation part && TextLength(part)) return true;
        return read is { Instance: IParameterReferenceOperation input,
            Property: { Name: "Length", ContainingType.SpecialType: SpecialType.System_String } }
            && Guards.NonEmptyText(read, input.Parameter);
    }

    private bool ValidateText(IOperation operation)
    {
        switch (operation)
        {
            case IImplicitIndexerReferenceOperation { Instance.Type.SpecialType: SpecialType.System_String,
                    LengthSymbol: IPropertySymbol { Name: "Length", ContainingType.SpecialType: SpecialType.System_String },
                    IndexerSymbol: IPropertySymbol { IsIndexer: true, ContainingType.SpecialType: SpecialType.System_String },
                    Argument: IUnaryOperation { OperatorKind: UnaryOperatorKind.Hat, OperatorMethod: null,
                        Type: INamedTypeSymbol type } index } fromEnd when FrameworkType(type, "System.Index"):
                CheckTextPosition(operation, fromEnd.Instance, index.Operand, fromEnd: true);
                return true;
            case IUnaryOperation { OperatorKind: UnaryOperatorKind.Hat, OperatorMethod: null,
                    Parent: IImplicitIndexerReferenceOperation { Instance.Type.SpecialType: SpecialType.System_String } }:
                return true;

            // C# excludes null before evaluating a property pattern. The
            // compiler-supplied receiver is local to this exact pattern.
            case IRecursivePatternOperation { MatchedType.SpecialType: SpecialType.System_String,
                    DeclaredSymbol: null, DeconstructSymbol: null, DeconstructionSubpatterns.IsEmpty: true,
                    PropertySubpatterns.Length: 1 } pattern:
                return TextLength(pattern.PropertySubpatterns[0]);
            case IPropertySubpatternOperation subpattern:
                return TextLength(subpattern);
            default:
                return false;
        }
    }

    private bool ValidateLoop(IOperation operation, IMethodSymbol owner)
    {
        switch (operation)
        {
            // The operations in the initializer, condition, updates and body
            // are still checked. No bound or termination fact follows from
            // admitting a loop or from a counter's initial value.
            case IForLoopOperation { Locals.Length: 1, Condition: IBinaryOperation
                    { OperatorKind: BinaryOperatorKind.LessThan, OperatorMethod: null,
                        LeftOperand: ILocalReferenceOperation left, RightOperand: { } end } } loop:
                return Counter(loop.Locals[0], owner) && SymbolEqualityComparer.Default.Equals(loop.Locals[0], left.Local) &&
                    (end is IPropertyReferenceOperation { Property.Name: "Length",
                        Property.ContainingType.SpecialType: SpecialType.System_String } ||
                     end is ILocalReferenceOperation { Type.SpecialType: SpecialType.System_Int32 });
            case IWhileLoopOperation { ConditionIsTop: true, Condition: IBinaryOperation
                    { OperatorKind: BinaryOperatorKind.ConditionalAnd, OperatorMethod: null,
                      LeftOperand: IBinaryOperation { OperatorMethod: null, LeftOperand: ILocalReferenceOperation limit,
                          RightOperand.Type.SpecialType: SpecialType.System_Int32 } } }:
                return Counter(limit.Local, owner);
            case IBranchOperation { BranchKind: BranchKind.Continue }:
                return true;
            case IIncrementOrDecrementOperation { OperatorMethod: null, IsLifted: false,
                    Target: ILocalReferenceOperation target } increment when Counter(target.Local, owner):
                if (increment.IsChecked)
                    Report(PurityAnalyzer.MayThrow, operation.Syntax.GetLocation(), "checked counter update");
                return true;
            default:
                return false;
        }
    }

    private static bool Counter(ILocalSymbol local, IMethodSymbol owner) =>
        local.Type.SpecialType == SpecialType.System_Int32 && local.RefKind == RefKind.None &&
        SymbolEqualityComparer.Default.Equals(local.ContainingSymbol, owner);

    private static bool TextLength(IPropertySubpatternOperation part) =>
        part.Member is IPropertyReferenceOperation { Property.Name: "Length",
            Property.ContainingType.SpecialType: SpecialType.System_String };

    private void CheckTextPosition(IOperation access, IOperation text, IOperation index, bool fromEnd = false)
    {
        if (text.ConstantValue.Value is string literal && index.ConstantValue.Value is int i &&
            (fromEnd ? i > 0 && i <= literal.Length : i >= 0 && i < literal.Length)) return;
        if (text is IParameterReferenceOperation p && index.ConstantValue.Value is int offset &&
            offset == (fromEnd ? 1 : 0) && Guards.NonEmptyText(access, p.Parameter)) return;
        Report(PurityAnalyzer.MayThrow, access.Syntax.GetLocation(), "null text or index outside the string");
    }

    // Both sides must come straight from typeof. A Type supplied by a
    // caller could override Equals, and a general reflection call can run code.
    private bool TypeComparison(IBinaryOperation operation) =>
        operation is { IsLifted: false, OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals,
            LeftOperand: ITypeOfOperation, RightOperand: ITypeOfOperation,
            OperatorMethod: { Name: "op_Equality" or "op_Inequality", IsStatic: true } comparison } &&
        FrameworkType(comparison.ContainingType, "System.Type");

    // Recognize only directly thrown framework exceptions. Keep walking the
    // arguments, including name, message and any boxed value, in source order.
    private bool DirectException(IOperation exception)
    {
        if (exception is IConversionOperation { IsImplicit: true, OperatorMethod: null,
                Conversion.IsReference: true } conversion)
            exception = conversion.Operand;
        if (exception is not IObjectCreationOperation { Initializer: null, Constructor: { } ctor } creation)
            return false;
        if (RangeException(creation)) return true;
        var type = ctor.ContainingType;
        return type.Name is "Exception" or "InvalidOperationException" or "ArgumentException" or
            "ArgumentNullException" or "ArgumentOutOfRangeException" or "OverflowException" or
            "NotSupportedException" or "DivideByZeroException" && FrameworkType(type, "System." + type.Name) &&
            ctor.Parameters.All(p => p.Type.SpecialType == SpecialType.System_String);
    }

    private static bool BoxedScalar(IConversionOperation cast) =>
        cast is { IsImplicit: true, OperatorMethod: null, Conversion.IsUserDefined: false,
            Type.SpecialType: SpecialType.System_Object, Operand.Type.IsValueType: true } && Scalar(cast.Operand.Type);

    private bool RangeException(IObjectCreationOperation creation) =>
        creation.Constructor is { Parameters.Length: 3 } ctor &&
        ctor.Parameters[0].Type.SpecialType == SpecialType.System_String &&
        ctor.Parameters[1].Type.SpecialType == SpecialType.System_Object &&
        ctor.Parameters[2].Type.SpecialType == SpecialType.System_String &&
        FrameworkType(ctor.ContainingType, "System.ArgumentOutOfRangeException") &&
        creation.Arguments.Any(a => a.Parameter?.Ordinal == 1 && a.Value is IConversionOperation box && BoxedScalar(box));

    // A source validator can observe whether its first argument is null.
    // Do not make object a value type for dispatch, storage or forwarding.
    // Every use of the parameter is checked again by the operation walker.
    private static bool GuardParameter(IParameterSymbol p, IMethodSymbol method) =>
        p is { Ordinal: 0, RefKind: RefKind.None, Type: { SpecialType: SpecialType.System_Object, TypeKind: TypeKind.Class } } &&
        method is { IsStatic: true, ReturnsVoid: true, IsGenericMethod: false, MethodKind: MethodKind.Ordinary,
            Parameters.Length: 2 } && method.Parameters[1].Type.SpecialType == SpecialType.System_String &&
        SymbolEqualityComparer.Default.Equals(p.ContainingSymbol, method);

    // These generic BCL guards can dispatch to the comparison or numeric
    // implementation of T. Restrict T and every bound to built-in integers.
    private bool IntegerGuard(IMethodSymbol method)
    {
        if (method is not { IsStatic: true, ReturnsVoid: true, TypeArguments.Length: 1,
                ContainingType.Name: "ArgumentOutOfRangeException" } ||
            method.TypeArguments[0].SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Int64))
            return false;
        int values = method.Name switch
        {
            "ThrowIfNegative" or "ThrowIfNegativeOrZero" or "ThrowIfZero" => 1,
            "ThrowIfLessThan" or "ThrowIfLessThanOrEqual" or
                "ThrowIfGreaterThan" or "ThrowIfGreaterThanOrEqual" => 2,
            _ => 0
        };
        if (values == 0 || method.Parameters.Length != values + 1 ||
            method.Parameters[values] is not { Type.SpecialType: SpecialType.System_String, RefKind: RefKind.None } ||
            !FrameworkType(method.ContainingType, "System.ArgumentOutOfRangeException")) return false;
        for (int i = 0; i < values; i++)
            if (method.Parameters[i].RefKind != RefKind.None ||
                !SymbolEqualityComparer.Default.Equals(method.Parameters[i].Type, method.TypeArguments[0])) return false;
        return true;
    }

    private bool NullGuard(IInvocationOperation call) =>
        call.TargetMethod is { IsStatic: true, Name: "ThrowIfNull", Parameters.Length: 2 } method &&
        method.Parameters[0].Type.SpecialType == SpecialType.System_Object &&
        method.Parameters[1].Type.SpecialType == SpecialType.System_String &&
        FrameworkType(method.ContainingType, "System.ArgumentNullException");

    private static bool GuardConversion(IConversionOperation cast) =>
        cast is { IsImplicit: true, OperatorMethod: null, Conversion.IsReference: true,
            Type.SpecialType: SpecialType.System_Object, Operand.Type.IsReferenceType: true };

    private bool ValidationCall(IInvocationOperation call, IMethodSymbol owner)
    {
        var method = call.TargetMethod;
        if (method.MethodKind != MethodKind.Ordinary || method.Parameters.Length != call.Arguments.Length) return false;
        if (method.ContainingType.SpecialType == SpecialType.System_Enum)
            return method is { Name: "IsDefined", IsStatic: true, TypeArguments.Length: 1,
                Parameters.Length: 1, ReturnType.SpecialType: SpecialType.System_Boolean } &&
                method.TypeArguments[0].TypeKind == TypeKind.Enum && method.Parameters[0].RefKind == RefKind.None &&
                SymbolEqualityComparer.Default.Equals(method.TypeArguments[0], method.Parameters[0].Type);
        if (method.ContainingType.SpecialType == SpecialType.System_Char)
        {
            if (method.Name == "ToString" && !method.IsStatic && method.Parameters.IsEmpty) return true;
            if (!method.IsStatic) return false;
            if (method.Name is "IsControl" or "IsSurrogate" &&
                method.Parameters.Length == 1 && method.Parameters[0].Type.SpecialType == SpecialType.System_Char) return true;
            if (method.Name != "IsSurrogatePair" || method.Parameters.Length != 2 ||
                method.Parameters[0].Type.SpecialType != SpecialType.System_String ||
                method.Parameters[1].Type.SpecialType != SpecialType.System_Int32 ||
                call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value is not { } text ||
                call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 1)?.Value is not { } index) return false;
            CheckTextPosition(call, text, index);
            return true;
        }
        if (IntegerGuard(method) || method is { IsStatic: true, ReturnsVoid: true, IsGenericMethod: false,
                Name: "ThrowIfNullOrEmpty" or "ThrowIfNullOrWhiteSpace",
                Parameters.Length: 2 } &&
            method.Parameters.All(p => p.RefKind == RefKind.None && p.Type.SpecialType == SpecialType.System_String) &&
            FrameworkType(method.ContainingType, "System.ArgumentException"))
        {
            Report(PurityAnalyzer.MayThrow, call.Syntax.GetLocation(), method.ContainingType.Name + "." + method.Name);
            return true;
        }
        if (!NullGuard(call)) return false;
        var value = call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value;
        if (value is IConversionOperation box && BoundGuardValue(box, owner) is { } actual)
        {
            if (actual.IsValueType && actual.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T)
                return true;
            value = box.Operand;
        }
        else if (value is IConversionOperation cast && GuardConversion(cast)) value = cast.Operand;
        else if (value is not IParameterReferenceOperation { Type.SpecialType: SpecialType.System_Object }) return false;
        if (!CoreLibrary.NonNullString(value))
            Report(PurityAnalyzer.MayThrow, call.Syntax.GetLocation(), "ArgumentNullException.ThrowIfNull");
        return true;
    }
}

internal static partial class Guards
{
    // A positive length on the same input proves both non-null and non-empty.
    // Only inspect direct bounds, or the components of a single conjunction.
    internal static bool NonEmptyText(IOperation use, IParameterSymbol parameter) =>
        ProvesInput(use, parameter, (condition, truth, input) =>
        {
            if (condition is IInvocationOperation { Arguments.Length: 1 } test)
                return !truth && CoreLibrary.IsNullTest(test.TargetMethod) && Same(test.Arguments[0].Value, input);
            if (!truth || condition is not IRecursivePatternOperation { PropertySubpatterns.Length: 1 } pattern ||
                pattern.PropertySubpatterns[0] is not { Member: IPropertyReferenceOperation
                    { Property.Name: "Length", Property.ContainingType.SpecialType: SpecialType.System_String } } prop)
                return false;
            return Positive(prop.Pattern) || prop.Pattern is IBinaryPatternOperation { OperatorKind: BinaryOperatorKind.And } pair &&
                (Positive(pair.LeftPattern) || Positive(pair.RightPattern));

            static bool Positive(IPatternOperation operation) => operation switch
            {
                IRelationalPatternOperation { OperatorKind: BinaryOperatorKind.GreaterThan, Value.ConstantValue.Value: int n } => n >= 0,
                IRelationalPatternOperation { OperatorKind: BinaryOperatorKind.GreaterThanOrEqual, Value.ConstantValue.Value: int n } => n >= 1,
                IConstantPatternOperation { Value.ConstantValue.Value: int n } => n >= 1,
                _ => false
            };
        });
}
