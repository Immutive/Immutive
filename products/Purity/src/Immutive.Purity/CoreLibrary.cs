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
        if (method.ContainingType.Name is "Math" or "MathF" && SymbolEqualityComparer.Default.Equals(method.ContainingType,
            compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly
                .GetTypeByMetadataName("System." + method.ContainingType.Name)))
            return MathContract(call, stable);
        if (method.ContainingType.SpecialType != text) return default;
        if (IsNullTest(method) || IsConcat(method) ||
            method.Name == "CompareOrdinal" && HasSignature(method, SpecialType.System_Int32, text, 2) ||
            method.Name == "Equals" && HasSignature(method, SpecialType.System_Boolean, text, 2))
            return CallContract.AssumePure();

        if (method.Name is "Equals" or "Compare" && method.Parameters.Length == 3 &&
            method.Parameters[0].Type.SpecialType == text && method.Parameters[1].Type.SpecialType == text &&
            SymbolEqualityComparer.Default.Equals(method.Parameters[2].Type,
                method.ContainingAssembly.GetTypeByMetadataName("System.StringComparison")))
        {
            var mode = Argument(call, 2);
            return CallContract.AssumePureWhen(mode != null && Guards.IsOrdinal(mode),
                $"string.{method.Name} requires StringComparison.Ordinal or OrdinalIgnoreCase");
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
            value is IInvocationOperation call && (IsConcat(call.TargetMethod) ||
                call.TargetMethod.Name == "ToString" && call.TargetMethod.ContainingType.Name == "Guid" &&
                SymbolEqualityComparer.Default.Equals(call.TargetMethod.ContainingType,
                    call.TargetMethod.ReturnType.ContainingAssembly.GetTypeByMetadataName("System.Guid")) ||
                call.TargetMethod.ContainingType.SpecialType == SpecialType.System_String &&
                call.TargetMethod.Name is "Trim" or "TrimStart" or "TrimEnd" or "ToLowerInvariant" or
                    "ToUpperInvariant" or "Replace" or "Substring" or "PadLeft" or "PadRight" or "Remove" or "Insert") ||
            value is IParameterReferenceOperation parameter && Guards.IsNonNull(value, parameter.Parameter);
    }

    internal static bool Numeric(SpecialType type) => type is SpecialType.System_Byte or SpecialType.System_SByte or
        SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or
        SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Single or SpecialType.System_Double or
        SpecialType.System_Decimal;

    // Called only for System.Math or System.MathF in the compilation's core assembly.
    private static CallContract MathContract(IInvocationOperation call, Func<IParameterReferenceOperation, bool> stable)
    {
        var method = call.TargetMethod;
        var type = method.ReturnType.SpecialType;
        if (!Numeric(type)) return default;
        bool floating = type is SpecialType.System_Single or SpecialType.System_Double;
        switch (method.Name)
        {
            case "Sign" when type == SpecialType.System_Int32 && method.Parameters.Length == 1 &&
                Numeric(method.Parameters[0].Type.SpecialType) &&
                HasSignature(method, type, method.Parameters[0].Type.SpecialType, 1):
                return CallContract.AssumePure(method.Parameters[0].Type.SpecialType is
                    SpecialType.System_Single or SpecialType.System_Double ? "Sign may receive NaN" : null);
            case "ILogB" when type == SpecialType.System_Int32 &&
                (HasSignature(method, type, SpecialType.System_Double, 1) ||
                 HasSignature(method, type, SpecialType.System_Single, 1)):
            case "ScaleB" when floating && method.IsStatic && method.Parameters.Length == 2 &&
                method.Parameters[0].Type.SpecialType == type &&
                method.Parameters[1].Type.SpecialType == SpecialType.System_Int32:
            case "FusedMultiplyAdd" when floating && HasSignature(method, type, type, 3):
            case "Min" or "Max" when HasSignature(method, type, type, 2):
                return CallContract.AssumePure();
            case "Abs" when HasSignature(method, type, type, 1) && call.Arguments.Length == 1:
                var value = call.Arguments[0].Value;
                if (floating || type == SpecialType.System_Decimal ||
                    value.ConstantValue.Value is sbyte b && b != sbyte.MinValue ||
                    value.ConstantValue.Value is short s && s != short.MinValue ||
                    value.ConstantValue.Value is int i && i != int.MinValue ||
                    value.ConstantValue.Value is long l && l != long.MinValue ||
                    type == SpecialType.System_Int64 && Arithmetic.FromInt(value) ||
                    value is IParameterReferenceOperation p && Guards.ExcludesMinimum(call, p.Parameter))
                    return CallContract.AssumePure();
                return CallContract.AssumePure(type switch
                {
                    SpecialType.System_Int32 => "Math.Abs (exclude int.MinValue or widen to long before calling)",
                    SpecialType.System_Int64 => "Math.Abs (exclude long.MinValue)",
                    _ => "Math.Abs (exclude the minimum value or widen to int before calling)"
                });
            case "Clamp" when HasSignature(method, type, type, 3):
                bool Stable(IOperation value) => value.ConstantValue.HasValue ||
                    value is IParameterReferenceOperation p && stable(p);
                bool ordered = Argument(call, 1) is { } min && Argument(call, 2) is { } max &&
                    Stable(min) && Stable(max) &&
                    (min.ConstantValue.Value is IComparable lower && max.ConstantValue.Value is { } upper &&
                     lower.GetType() == upper.GetType() && lower.CompareTo(upper) <= 0 || Guards.IsOrdered(call, min, max));
                return CallContract.AssumePure(ordered ? null : "Math.Clamp (ensure min <= max)");
            case "Ceiling" or "Floor" or "Truncate" when HasSignature(method, type, type, 1):
            case "Acos" or "Asin" or "Atan" or "Cos" or "Sin" or "Tan" or "Sqrt" or "Cbrt" or
                "Exp" or "Log" or "Log2" or "Log10" or "Acosh" or "Asinh" or "Atanh" or "Cosh" or
                "Sinh" or "Tanh" or "BitIncrement" or "BitDecrement" or "ReciprocalEstimate" or
                "ReciprocalSqrtEstimate" when floating && HasSignature(method, type, type, 1):
            case "Atan2" or "Pow" or "Log" or "CopySign" or "IEEERemainder" or "MaxMagnitude" or
                "MinMagnitude" when floating && HasSignature(method, type, type, 2):
                return CallContract.AssumePure();
            case "Round" when (floating || type == SpecialType.System_Decimal) &&
                method.Parameters.Length is >= 1 and <= 3 && method.Parameters[0].Type.SpecialType == type:
                int digits = type == SpecialType.System_Single ? 6 : floating ? 15 : 28;
                foreach (var option in method.Parameters.Skip(1))
                {
                    bool precision = option.Type.SpecialType == SpecialType.System_Int32;
                    if (!precision && !SymbolEqualityComparer.Default.Equals(option.Type,
                        method.ContainingAssembly.GetTypeByMetadataName("System.MidpointRounding"))) return default;
                    if (Argument(call, option.Ordinal)?.ConstantValue.Value is not int n ||
                        n < 0 || n > (precision ? digits : 4))
                        return CallContract.AssumePure("rounding precision or mode may be out of range");
                }
                return CallContract.AssumePure();
            default:
                return default;
        }
    }
}
