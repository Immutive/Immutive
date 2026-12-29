using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System;
using System.Linq;

namespace Immutive.Purity;

// A contract is evaluated at each call site. Its default value leaves the call
// to source inspection. Purity and normal completion are independent.
internal readonly struct CallContract
{
    public bool Recognized { get; }
    public string? UnmetCondition { get; }
    public string? ExceptionRisk { get; }

    private CallContract(string? unmetCondition, string? exceptionRisk) =>
        (Recognized, UnmetCondition, ExceptionRisk) = (true, unmetCondition, exceptionRisk);

    public static CallContract AssumePure(string? exceptionRisk = null) => new(null, exceptionRisk);

    public static CallContract AssumePureWhen(bool proven, string requirement) =>
        new(proven ? null : requirement, null);
}

// Contracts apply to resolved .NET overloads, never to a method name alone.
// Inspection still checks interception and visits all arguments and receivers.
internal static class CoreLibrary
{
    private static bool HasSignature(IMethodSymbol method, SpecialType result, SpecialType input, int count) =>
        method.IsStatic && method.MethodKind == MethodKind.Ordinary && !method.IsGenericMethod &&
        method.RefKind == RefKind.None && method.ReturnType.SpecialType == result &&
        method.Parameters.Length == count &&
        method.Parameters.All(p => p.RefKind == RefKind.None && p.Type.SpecialType == input);

    public static bool IsNullTest(IMethodSymbol method) =>
        method.ContainingType.SpecialType == SpecialType.System_String &&
        method.Name is "IsNullOrEmpty" or "IsNullOrWhiteSpace" &&
        HasSignature(method, SpecialType.System_Boolean, SpecialType.System_String, 1);

    public static bool IsEmptyField(IFieldSymbol field) =>
        field is { IsStatic: true, IsReadOnly: true, Name: "Empty",
            ContainingType.SpecialType: SpecialType.System_String, Type.SpecialType: SpecialType.System_String };

    private static bool IsConcat(IMethodSymbol method) =>
        method.ContainingType.SpecialType == SpecialType.System_String && method.Name == "Concat" &&
        method.Parameters.Length is >= 2 and <= 4 &&
        HasSignature(method, SpecialType.System_String, SpecialType.System_String, method.Parameters.Length);

    public static CallContract Resolve(IInvocationOperation call, Compilation compilation,
        Func<IParameterReferenceOperation, bool> stable)
    {
        const SpecialType text = SpecialType.System_String;
        var method = call.TargetMethod;
        if (method.ContainingType.Name == "Math" && SymbolEqualityComparer.Default.Equals(method.ContainingType,
            compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly.GetTypeByMetadataName("System.Math")))
            return MathContract(call, stable);
        if (method.ContainingType.SpecialType != text) return default;
        if (IsNullTest(method) || IsConcat(method) ||
            method.Name == "CompareOrdinal" && HasSignature(method, SpecialType.System_Int32, text, 2) ||
            method.Name == "Equals" && HasSignature(method, SpecialType.System_Boolean, text, 2))
            return CallContract.AssumePure();

        if (method.Name == "Equals" && method.Parameters.Length == 3 &&
            method.Parameters[0].Type.SpecialType == text && method.Parameters[1].Type.SpecialType == text &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type,
                method.ContainingAssembly.GetTypeByMetadataName("System.StringComparison")))
        {
            var mode = Argument(call, 2);
            return CallContract.AssumePureWhen(mode != null && Guards.IsOrdinal(mode),
                "string.Equals requires StringComparison.Ordinal or OrdinalIgnoreCase");
        }
        return default;
    }

    // Named arguments can occur in any order.
    private static IOperation? Argument(IInvocationOperation call, int ordinal) =>
        call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == ordinal)?.Value;

    // A nullable annotation is not a runtime check. Prove a non-null value at
    // this particular access, including the fallback of a coalescing expression.
    public static bool NonNullString(IOperation value)
    {
        if (value is ICoalesceOperation coalesce) value = coalesce.WhenNull;
        return value.ConstantValue.Value is string || value is IConditionalAccessInstanceOperation ||
            value is IFieldReferenceOperation field && IsEmptyField(field.Field) ||
            value is IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null,
                Type.SpecialType: SpecialType.System_String } ||
            value is IInvocationOperation call && IsConcat(call.TargetMethod) ||
            value is IParameterReferenceOperation parameter && Guards.IsNonNull(value, parameter.Parameter);
    }

    // Called only for System.Math in the compilation's core assembly.
    private static CallContract MathContract(IInvocationOperation call, Func<IParameterReferenceOperation, bool> stable)
    {
        var method = call.TargetMethod;
        var type = method.ReturnType.SpecialType;
        if (type is not (SpecialType.System_Int32 or SpecialType.System_Int64)) return default;
        switch (method.Name)
        {
            case "Min" or "Max" when HasSignature(method, type, type, 2):
                return CallContract.AssumePure();
            case "Abs" when HasSignature(method, type, type, 1) && call.Arguments.Length == 1:
                var value = call.Arguments[0].Value;
                if (value.ConstantValue.Value is int i && i != int.MinValue ||
                    value.ConstantValue.Value is long l && l != long.MinValue ||
                    type == SpecialType.System_Int64 && Arithmetic.FromInt(value) ||
                    value is IParameterReferenceOperation p && Guards.ExcludesMinimum(call, p.Parameter))
                    return CallContract.AssumePure();
                return CallContract.AssumePure(type == SpecialType.System_Int32
                    ? "Math.Abs (exclude int.MinValue or widen to long before calling)"
                    : "Math.Abs (exclude long.MinValue)");
            case "Clamp" when HasSignature(method, type, type, 3):
                bool Stable(IOperation value) => value.ConstantValue.HasValue ||
                    value is IParameterReferenceOperation p && stable(p);
                bool ordered = Argument(call, 1) is { } min && Argument(call, 2) is { } max &&
                    Stable(min) && Stable(max) && Guards.IsOrdered(call, min, max);
                return CallContract.AssumePure(ordered ? null : "Math.Clamp (ensure min <= max)");
            default:
                return default;
        }
    }
}
