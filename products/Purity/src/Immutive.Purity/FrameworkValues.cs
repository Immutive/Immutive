using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Never select a source type by its simple name. Classify closed values
    // once per inspection. Share Row's budget for recursive combinations.
    private bool CalendarOrId(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "DateOnly" or "TimeOnly" or "DateTime" or "DateTimeOffset" or
            "TimeSpan" or "Guid", IsGenericType: false } t && FrameworkType(t, "System." + t.Name);

    private bool FrameworkValue(ITypeSymbol? type)
    {
        if (CalendarOrId(type)) return true;
        if (type is not INamedTypeSymbol { IsGenericType: true } t) return false;
        var definition = t.TupleUnderlyingType?.OriginalDefinition ?? t.OriginalDefinition;
        if (definition.SpecialType != SpecialType.System_Nullable_T &&
            !(definition.Name == "ValueTuple" && FrameworkType(definition, "System." + definition.MetadataName)) &&
            !(definition.Name == "KeyValuePair" && FrameworkType(definition, "System.Collections.Generic.KeyValuePair`2")))
            return false;

        if (rows.TryGetValue(t, out var verified)) return verified;
        if (--inputBudget < 0 || !HasStack()) return false;
        rows.Set(t, false);
        return rows.Set(t, t.TypeArguments.All(Value));
    }

    // Return true only to delegate the children to the normal operation walker.
    // Even a recognized method can receive an effectful argument.
    private bool TryFrameworkValue(IOperation op)
    {
        switch (op)
        {
            case IDefaultValueOperation when FrameworkValue(op.Type):
            case ITupleOperation when FrameworkValue(op.Type):
            case IFieldReferenceOperation { Field: { IsStatic: false } field } when
                field.ContainingType.IsTupleType && FrameworkValue(field.ContainingType) && Value(field.Type):
            case IFieldReferenceOperation { Field: { IsStatic: true, IsReadOnly: true,
                Name: "Empty" or "MinValue" or "MaxValue" or "Zero" or "UnixEpoch" } constant }
                when CalendarOrId(constant.ContainingType):
                return true;
            case ILiteralOperation { Type: null, ConstantValue: { HasValue: true, Value: null }, Parent: IConversionOperation nullable }
                when NullableValue(nullable.Type) != null:
            // For built-in nullable equality Roslyn can omit the conversion
            // on the null literal. Never infer the same for another operator.
            case ILiteralOperation { ConstantValue: { HasValue: true, Value: null }, Parent: IBinaryOperation
                { OperatorMethod: null, OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals } test }
                when NullableValue(test.LeftOperand.Type) != null || NullableValue(test.RightOperand.Type) != null:
            case IConversionOperation { IsImplicit: true, OperatorMethod: null, Conversion.IsReference: true,
                Operand: IPropertyReferenceOperation provider } when IsInvariant(provider):
                return true;
            case IConversionOperation { OperatorMethod: null, Conversion.IsUserDefined: false } conversion:
                if (conversion.Conversion.IsIdentity && FrameworkValue(op.Type)) return true;
                if (NullableValue(op.Type) is { } target && (conversion.Operand.ConstantValue is
                    { HasValue: true, Value: null } || SymbolEqualityComparer.Default.Equals(conversion.Operand.Type, target)))
                    return true;
                if (NullableValue(conversion.Operand.Type) is { } source &&
                    SymbolEqualityComparer.Default.Equals(op.Type, source))
                {
                    RequireValue(conversion.Operand, conversion);
                    return true;
                }
                return false;
            case ICoalesceOperation { ValueConversion.IsUserDefined: false } coalesce
                when NullableValue(coalesce.Value.Type) is { } underlying &&
                (SymbolEqualityComparer.Default.Equals(op.Type, underlying) ||
                 SymbolEqualityComparer.Default.Equals(op.Type, coalesce.Value.Type)):
                return true;
            case IPropertyReferenceOperation read:
                return FrameworkProperty(read);
            case IObjectCreationOperation creation:
                return FrameworkCreation(creation);
            case IBinaryOperation { OperatorMethod: null, IsLifted: true } binary
                when Scalar(op.Type) || NullableValue(op.Type) is { } result && Scalar(result):
                if (Arithmetic.Risk(binary) is { } risk)
                    Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), risk);
                return true;
            case IBinaryOperation { OperatorMethod: { } method } binary when CalendarOrId(method.ContainingType):
                if (binary.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals or
                    BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual or
                    BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual) return true;
                if (binary.OperatorKind == BinaryOperatorKind.Subtract && method.ContainingType.Name != "TimeSpan" &&
                    SymbolEqualityComparer.Default.Equals(binary.LeftOperand.Type, binary.RightOperand.Type)) return true;
                if (binary.OperatorKind == BinaryOperatorKind.Divide && op.Type?.SpecialType == SpecialType.System_Double)
                    return true;
                return MayFail(op, "time arithmetic exceeds the representable range");
            case IUnaryOperation { OperatorMethod: { } method } unary when CalendarOrId(method.ContainingType):
                return unary.OperatorKind == UnaryOperatorKind.Plus || MayFail(op, "negating TimeSpan.MinValue");
            case IInvocationOperation { TargetMethod: { MethodKind: MethodKind.Ordinary, IsGenericMethod: false } method } call
                when method.Parameters.Length == call.Arguments.Length:
                if (!ValueCall(call, method)) return false;
                if (InterceptedQuery(call))
                    Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "intercepted framework call");
                return true;
            default:
                return false;
        }
    }

    private bool FrameworkProperty(IPropertyReferenceOperation read)
    {
        var property = read.Property;
        if (property.IsStatic)
            return IsInvariant(read) || CalendarOrId(property.ContainingType) &&
                property.Name is "MinValue" or "MaxValue";
        if (property.ContainingType.Name == "KeyValuePair" && FrameworkValue(property.ContainingType))
            return property.Name is "Key" or "Value";
        if (read.Instance is { } instance && NullableValue(property.ContainingType) != null)
        {
            if (property.Name == "Value") RequireValue(instance, read);
            return property.Name is "HasValue" or "Value";
        }
        return CalendarOrId(property.ContainingType) && property.Name is
            "Ticks" or "Date" or "Year" or "Month" or "Day" or "DayOfYear" or "DayOfWeek" or
            "Hour" or "Minute" or "Second" or "Millisecond" or "Microsecond" or "Nanosecond" or
            "DayNumber" or "Kind" or "TimeOfDay" or "DateTime" or "UtcDateTime" or "UtcTicks" or "Offset" or
            "Days" or "Hours" or "Minutes" or "Seconds" or "Milliseconds" or "Microseconds" or "Nanoseconds" or
            "TotalDays" or "TotalHours" or "TotalMinutes" or "TotalSeconds" or "TotalMilliseconds" or
            "TotalMicroseconds" or "TotalNanoseconds" or "Version" or "Variant";
    }

    private bool FrameworkCreation(IObjectCreationOperation op)
    {
        switch (op)
        {
            case IObjectCreationOperation { Constructor: { ContainingType.SpecialType: SpecialType.System_String,
                    Parameters.Length: 2 } repeat, Initializer: null, Arguments.Length: 2 } text
                when repeat.Parameters[0].Type.SpecialType == SpecialType.System_Char &&
                     repeat.Parameters[1].Type.SpecialType == SpecialType.System_Int32:
                // Count is the second parameter, not necessarily the second argument.
                // Use the CoreCLR String.MaxLength bound for constant counts.
                var count = text.Arguments[0].Parameter?.Ordinal == 1 ? text.Arguments[0] : text.Arguments[1];
                return count.Value.ConstantValue.Value is int and >= 0 and <= 0x3FFFFFDF ||
                    MayFail(text, "string repetition count may be negative or too large");
            case IObjectCreationOperation { Constructor: { } ctor, Initializer: null } creation
                when FrameworkValue(ctor.ContainingType):
                if (!ctor.ContainingType.IsGenericType) return ValueConstructor(creation, ctor);
                // ValueTuple<T1,...,T7,TRest> only constrains TRest to struct
                // at compile time. Its constructor checks for a tuple at runtime.
                if (ctor.Parameters.Length != 8) return true;
                return ctor.Parameters[7].Type is INamedTypeSymbol { Name: "ValueTuple" } rest &&
                    FrameworkType(rest.TupleUnderlyingType?.OriginalDefinition ?? rest.OriginalDefinition,
                        "System." + rest.MetadataName) ||
                    MayFail(creation, "the eighth ValueTuple argument must be a ValueTuple");
            default:
                return false;
        }
    }

    private ITypeSymbol? NullableValue(ITypeSymbol? type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n &&
        FrameworkValue(n) ? n.TypeArguments[0] : null;

    private void RequireValue(IOperation source, IOperation use)
    {
        if (source is IObjectCreationOperation { Arguments.Length: 1 }) return;
        bool Same(IOperation other) => SameSource(source, other);
        if (!Guards.IsInitialized(source, Same, p => p.Name == "HasValue" && NullableValue(p.ContainingType) != null,
                expected: true) && !Guards.IsNonNull(source, Same))
            MayFail(use, "empty nullable value (check HasValue)");
    }

    // This is a possible exception, independent of any hidden-state finding.
    private bool MayFail(IOperation op, string reason)
    {
        Report(PurityAnalyzer.MayThrow, op.Syntax.GetLocation(), reason);
        return true;
    }

    private bool ValueCall(IInvocationOperation call, IMethodSymbol method)
    {
        var type = method.ContainingType;
        var p = method.Parameters;
        if (NullableValue(type) != null)
            return method.Name == "GetValueOrDefault" && p.Length <= 1;
        if (type.SpecialType == SpecialType.System_String && !method.IsStatic)
            return StringCall(call, method);
        if (type.SpecialType == SpecialType.System_Char && method.IsStatic &&
            p.Length == 1 && p[0].Type.SpecialType == SpecialType.System_Char)
            return method.Name is "IsDigit" or "IsLetter" or "IsLetterOrDigit" or "IsWhiteSpace" or
                "IsLower" or "IsUpper" or "ToLowerInvariant" or "ToUpperInvariant" or "IsControl" or
                "IsHighSurrogate" or "IsLowSurrogate" or "IsSurrogate" or "IsNumber" or "IsPunctuation" or
                "IsSeparator" or "IsSymbol" or "IsAscii" or "IsAsciiDigit" or "IsAsciiLetter" or
                "IsAsciiLetterLower" or "IsAsciiLetterUpper" or "IsAsciiLetterOrDigit" or "IsAsciiHexDigit" or
                "IsAsciiHexDigitLower" or "IsAsciiHexDigitUpper" or "GetNumericValue" or "GetUnicodeCategory";
        // Only exact primitive overloads, never the object/interface forms.
        if (!method.IsStatic && call.Instance?.Type?.SpecialType == type.SpecialType &&
            (type.SpecialType is SpecialType.System_Char or SpecialType.System_Boolean ||
                CoreLibrary.Numeric(type.SpecialType)) && p.Length == 1 && p[0].RefKind == RefKind.None &&
            p[0].Type.SpecialType == type.SpecialType && method.Name is "Equals" or "CompareTo") return true;
        if (method.IsStatic && p.Length is 1 or 2 && p.All(a => a.RefKind == RefKind.None) &&
            p[0].Type.SpecialType is >= SpecialType.System_SByte and <= SpecialType.System_UInt64 &&
            (type.SpecialType == p[0].Type.SpecialType ||
                type.Name == "BitOperations" && (FrameworkType(type, "System.Numerics.BitOperations") ||
                    LibraryType(type, "System.Runtime", "System.Numerics.BitOperations"))))
        {
            if (p.Length == 1 && method.Name is "IsPow2" or "LeadingZeroCount" or "TrailingZeroCount" or
                "PopCount" or "IsEvenInteger" or "IsOddInteger" or "IsPositive" or "IsNegative" or
                "RoundUpToPowerOf2") return true;
            if (p.Length == 1 && method.Name == "Log2" && p[0].Type.SpecialType is
                SpecialType.System_UInt32 or SpecialType.System_UInt64) return true;
            if (p.Length == 2 && p[1].Type.SpecialType == SpecialType.System_Int32 &&
                method.Name is "RotateLeft" or "RotateRight") return true;
        }
        if (CoreLibrary.Numeric(type.SpecialType))
        {
            if (type.SpecialType is SpecialType.System_Single or SpecialType.System_Double)
            {
                if (method.IsStatic && p.Length == 1 && p[0].Type.SpecialType == type.SpecialType)
                    return method.Name is "IsNaN" or "IsInfinity" or "IsFinite" or "IsNegativeInfinity" or
                        "IsPositiveInfinity" or "IsNegative" or "IsPositive" or "IsNormal" or "IsSubnormal" or
                        "IsInteger" or "IsEvenInteger" or "IsOddInteger" or "IsRealNumber";
                // Only the exact primitive implementations. No boxed/object dispatch
                // or guarantee that hash values persist across runtimes.
                if (!method.IsStatic && call.Instance?.Type?.SpecialType == type.SpecialType)
                {
                    if (method.Name == "GetHashCode")
                        return method.ReturnType.SpecialType == SpecialType.System_Int32 && p.IsEmpty;
                }
            }
            if (method.Name == "ToString" && !method.IsStatic && p.Length == 1 && InvariantProvider(call, 0))
                return true;
            if (method.Name == "ToString" && !method.IsStatic && p.Length == 2 &&
                p[0].Type.SpecialType == SpecialType.System_String && InvariantProvider(call, 1))
                return Argument(call, 0)?.ConstantValue.Value is string format && NumericFormat(format, type.SpecialType) ||
                    MayFail(call, "numeric format may be invalid");
            if (method.Name == "Parse" && method.IsStatic && p.Length == 2 &&
                p[0].Type.SpecialType == SpecialType.System_String && InvariantProvider(call, 1))
                return MayFail(call, "numeric text may be invalid or outside its range");
            return false;
        }
        if (!CalendarOrId(type)) return false;
        if (method.IsStatic && method.Name is "Compare" or "Equals" && p.Length == 2 ||
            !method.IsStatic && method.Name is "CompareTo" or "Equals" && p.Length == 1)
            return p.All(x => SymbolEqualityComparer.Default.Equals(x.Type, type));

        if (type.Name == "DateTime" && method.Name is "IsLeapYear" or "DaysInMonth")
        {
            bool valid = Argument(call, 0)?.ConstantValue.Value is int year and >= 1 and <= 9999 &&
                (p.Length == 1 || Argument(call, 1)?.ConstantValue.Value is int month and >= 1 and <= 12);
            return valid || MayFail(call, "year or month may be out of range");
        }
        if (type.Name == "Guid")
        {
            if (method.Name is "NewGuid" or "CreateVersion7")
            {
                Report(PurityAnalyzer.Effect, call.Syntax.GetLocation(), "generates a random identifier");
                return true;
            }
            if (method.Name == "Parse" && p.Length == 1 && p[0].Type.SpecialType == SpecialType.System_String)
                return MayFail(call, "identifier text may be invalid");
            return method.Name == "ToString" && (p.IsEmpty ||
                p.Length == 1 && p[0].Type.SpecialType == SpecialType.System_String &&
                (Argument(call, 0)?.ConstantValue.Value is "D" or "N" or "B" or "P" or "X" ||
                 MayFail(call, "identifier format may be invalid")));
        }

        // A DateTime without a fixed offset cannot be converted through the
        // machine's local time zone without consulting ambient state.
        return (type.Name, method.Name, p.Length) switch
        {
            ("DateOnly" or "TimeOnly", "FromDateTime", 1) or ("DateOnly", "ToDateTime", 1) or
            ("TimeOnly", "ToTimeSpan", 0) or ("TimeOnly", "IsBetween", 2) or ("TimeOnly", "Add", 1) or
            ("DateTimeOffset", "ToUniversalTime" or "ToUnixTimeSeconds" or "ToUnixTimeMilliseconds", 0) or
            ("TimeSpan", "FromTicks", 1) => true,
            ("DateOnly" or "DateTime" or "DateTimeOffset", "AddDays" or "AddMonths" or "AddYears", 1) or
            ("DateTime" or "DateTimeOffset" or "TimeSpan", "Add" or "Subtract", 1) or
            ("DateTimeOffset", "FromUnixTimeSeconds" or "FromUnixTimeMilliseconds", 1) or
            ("TimeSpan", "FromDays" or "FromHours" or "FromMinutes" or "FromSeconds" or "FromMilliseconds", 1) or
            ("TimeOnly", "FromTimeSpan", 1) or ("DateOnly", "FromDayNumber", 1) =>
                MayFail(call, "date or duration may be out of range"),
            _ => false
        };
    }

    private bool ValueConstructor(IObjectCreationOperation op, IMethodSymbol ctor)
    {
        if (ctor.Parameters.IsEmpty) return true;
        if (ctor.ContainingType.Name == "Guid")
            return ctor.Parameters.Length == 1 && ctor.Parameters[0].Type.SpecialType == SpecialType.System_String &&
                MayFail(op, "identifier text may be invalid");
        if (ctor.Parameters.Length == 1 && ctor.Parameters[0].Type.SpecialType == SpecialType.System_Int64)
            return ctor.ContainingType.Name == "TimeSpan" || MayFail(op, "ticks may be out of range");
        // DateTimeOffset(DateTime), calendars and providers can read external state.
        if (!ctor.Parameters.All(p => p.Type.SpecialType == SpecialType.System_Int32)) return false;
        int? Part(int index) => op.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == index)?.Value.ConstantValue.Value as int?;
        bool proven = ctor.ContainingType.Name switch
        {
            "DateOnly" or "DateTime" when ctor.Parameters.Length == 3 =>
                Part(0) is int year and >= 1 and <= 9999 && Part(1) is int month and >= 1 and <= 12 &&
                Part(2) is int day and >= 1 && day <= System.DateTime.DaysInMonth(year, month),
            "TimeOnly" => Part(0) is >= 0 and < 24 && Part(1) is >= 0 and < 60 &&
                (ctor.Parameters.Length < 3 || Part(2) is >= 0 and < 60) &&
                (ctor.Parameters.Length < 4 || Part(3) is >= 0 and < 1000) &&
                (ctor.Parameters.Length < 5 || Part(4) is >= 0 and < 1000),
            _ => false
        };
        return proven || MayFail(op, "date or duration may be out of range");
    }

    private static IOperation? Argument(IInvocationOperation call, int ordinal) =>
        call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == ordinal)?.Value;

    // Recognize simple placeholders and byte hex without executing a formatter.
    // An unchecked format still has a fixed culture but may fail at runtime.
    private static bool NumericFormat(string format, SpecialType type) =>
        type == SpecialType.System_Byte && format is "X2" or "x2" ||
        format.Length <= 64 && format.All(c => c is '0' or '#' or '.') && format.Count(c => c == '.') <= 1;

    private bool IsInvariant(IPropertyReferenceOperation read) =>
        read.Property is { IsStatic: true, Name: "InvariantCulture" } property &&
        FrameworkType(property.ContainingType, "System.Globalization.CultureInfo");

    private bool InvariantProvider(IInvocationOperation call, int index) =>
        Argument(call, index) is IConversionOperation { IsImplicit: true, OperatorMethod: null,
            Conversion.IsReference: true, Operand: IPropertyReferenceOperation read } && IsInvariant(read);

    private bool StringCall(IInvocationOperation call, IMethodSymbol method)
    {
        var p = method.Parameters;
        bool mode = p.Length == 2 && p[1].Type is INamedTypeSymbol comparison &&
            FrameworkType(comparison, "System.StringComparison");
        if (mode && (Argument(call, 1) is not { } value || !Guards.IsOrdinal(value))) return false;
        bool text = p.Length != 0 && p[0].Type.SpecialType == SpecialType.System_String;
        bool character = p.Length != 0 && p[0].Type.SpecialType == SpecialType.System_Char;
        if (method.Name == "Replace" && p.Length is 2 or 3 && text &&
            p[1].Type.SpecialType == SpecialType.System_String)
        {
            if (p.Length == 3 && (p[2].Type is not INamedTypeSymbol kind ||
                !FrameworkType(kind, "System.StringComparison") || Argument(call, 2) is not { } option ||
                !Guards.IsOrdinal(option))) return false;
            return call.Instance != null && CoreLibrary.NonNullString(call.Instance) &&
                Argument(call, 0)?.ConstantValue.Value is string { Length: > 0 } ||
                MayFail(call, "string receiver may be null or old value may be empty or null");
        }
        if (method.Name is "PadLeft" or "PadRight" && p.Length is 1 or 2 &&
            p[0].Type.SpecialType == SpecialType.System_Int32 &&
            (p.Length == 1 || p[1].Type.SpecialType == SpecialType.System_Char))
            return call.Instance != null && CoreLibrary.NonNullString(call.Instance) &&
                Argument(call, 0)?.ConstantValue.Value is int width && width >= 0 ||
                MayFail(call, "string receiver may be null or padding width negative");
        if (method.Name is "IndexOf" or "LastIndexOf" && text && p.Length is 3 or 4 &&
            p[p.Length - 1].Type is INamedTypeSymbol comparisonType &&
            FrameworkType(comparisonType, "System.StringComparison") &&
            Argument(call, p.Length - 1) is { } comparisonValue && Guards.IsOrdinal(comparisonValue) &&
            p.Skip(1).Take(p.Length - 2).All(a => a.Type.SpecialType == SpecialType.System_Int32))
            return MayFail(call, "string argument or range may be invalid");
        if (method.Name == "Remove" && p.Length is 1 or 2 && p.All(a => a.Type.SpecialType == SpecialType.System_Int32) ||
            method.Name == "Insert" && p.Length == 2 && p[0].Type.SpecialType == SpecialType.System_Int32 &&
                p[1].Type.SpecialType == SpecialType.System_String ||
            method.Name is "IndexOf" or "LastIndexOf" && character && p.Length is 2 or 3 &&
                p.Skip(1).All(a => a.Type.SpecialType == SpecialType.System_Int32))
            return MayFail(call, "string argument or range may be invalid");
        bool supported = method.Name switch
        {
            "Trim" or "TrimStart" or "TrimEnd" => p.IsEmpty || character && p.Length == 1,
            "ToLowerInvariant" or "ToUpperInvariant" => p.IsEmpty,
            "Equals" => text && (mode || p.Length == 1),
            "Contains" => (text || character) && (mode || p.Length == 1),
            "StartsWith" or "EndsWith" or "IndexOf" or "LastIndexOf" => text && mode ||
                p.Length == 1 && p[0].Type.SpecialType == SpecialType.System_Char,
            "Replace" => p.Length == 2 && p.All(a => a.Type.SpecialType == SpecialType.System_Char),
            _ => false
        };
        if (!supported) return false;
        if (call.Instance == null || !CoreLibrary.NonNullString(call.Instance) ||
            text && method.Name != "Equals" && (Argument(call, 0) is not { } arg || !CoreLibrary.NonNullString(arg)))
            MayFail(call, "string receiver or search text may be null");
        return true;
    }
}
