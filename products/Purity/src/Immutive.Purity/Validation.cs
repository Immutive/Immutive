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
        switch (operation)
        {
            case IInvocationOperation call when ValidationCall(call):
                if (InterceptedQuery(call))
                    Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "intercepted validation call");
                return true;
            case IConversionOperation { Parent: IArgumentOperation { Parameter.Ordinal: 0,
                Parent: IInvocationOperation guard } } convert when NullGuard(guard) && TextToObject(convert):
                return true;
            case IPropertyReferenceOperation { Instance: { } text, Property: { IsIndexer: true,
                    ContainingType.SpecialType: SpecialType.System_String }, Arguments.Length: 1 } read:
                CheckTextPosition(operation, text, read.Arguments[0].Value);
                return true;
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
            case IPropertyReferenceOperation { Parent: IPropertySubpatternOperation part } when TextLength(part):
            case IPropertyReferenceOperation { Instance: IParameterReferenceOperation textInput,
                Property: { Name: "Length", ContainingType.SpecialType: SpecialType.System_String } }
                when Guards.NonEmptyText(operation, textInput.Parameter):
            case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.PatternInput,
                    Parent: IPropertyReferenceOperation { Parent: IPropertySubpatternOperation p } } when TextLength(p):
                return true;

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

    private bool NullGuard(IInvocationOperation call) =>
        call.TargetMethod is { IsStatic: true, Name: "ThrowIfNull", Parameters.Length: 2 } method &&
        method.Parameters[0].Type.SpecialType == SpecialType.System_Object &&
        method.Parameters[1].Type.SpecialType == SpecialType.System_String &&
        FrameworkType(method.ContainingType, "System.ArgumentNullException");

    private static bool TextToObject(IConversionOperation cast) =>
        cast is { IsImplicit: true, OperatorMethod: null, Conversion.IsReference: true,
            Type.SpecialType: SpecialType.System_Object, Operand.Type.SpecialType: SpecialType.System_String };

    private bool ValidationCall(IInvocationOperation call)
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
        if (!NullGuard(call) || call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value is not
            IConversionOperation cast || !TextToObject(cast)) return false;
        if (!CoreLibrary.NonNullString(cast.Operand))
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
