using System.Globalization;
using System.Numerics;
using Immutive.StructuralView.Editing;

namespace Immutive.StructuralView.Inputs;

// Text entry deliberately avoids grouping separators and lossy display rounding.
internal static class Scalar<V>
{
    internal static readonly Type Type = Nullable.GetUnderlyingType(typeof(V)) ?? typeof(V);
    internal static readonly bool Supported = Type.IsEnum || Type == typeof(string) ||
        Type == typeof(Guid) || Type == typeof(DateOnly) || Type == typeof(TimeOnly) ||
        Type == typeof(TimeSpan) || Type == typeof(DateTimeOffset) || Type == typeof(BigInteger) ||
        Type == typeof(Int128) || Type == typeof(UInt128) || Type == typeof(Half) ||
        System.Type.GetTypeCode(Type) is >= TypeCode.Boolean and <= TypeCode.DateTime;

    internal static string Format(V v, CultureInfo culture) => v switch
    {
        null => "",
        DateTime t => t.ToString("O", culture),
        DateTimeOffset t => t.ToString("O", culture),
        DateOnly d => d.ToString("O", culture),
        TimeOnly t => t.ToString("O", culture),
        IFormattable f => f.ToString(null, culture),
        _ => v.ToString() ?? ""
    };

    internal static (bool, V) Parse(string s, CultureInfo culture)
    {
        var parsed = ParseExact(s, culture);
        return (parsed.Error == null, parsed.Value);
    }

    internal static (V Value, EditInputError? Error) ParseExact(string s, CultureInfo culture,
        bool requireRoundTrip = false)
    {
        const NumberStyles number = NumberStyles.Float;
        try
        {
            object? v = Type == typeof(string) ? s :
                Type == typeof(decimal) ? decimal.Parse(s, number, culture) :
                Type == typeof(double) ? double.Parse(s, number, culture) :
                Type == typeof(float) ? float.Parse(s, number, culture) :
                Type == typeof(Half) ? Half.Parse(s, number, culture) :
                Type == typeof(Int128) ? Int128.Parse(s, culture) :
                Type == typeof(UInt128) ? UInt128.Parse(s, culture) :
                Type == typeof(BigInteger) ? BigInteger.Parse(s, culture) :
                Type == typeof(DateTime) ? DateTime.Parse(s, culture, DateTimeStyles.RoundtripKind) :
                Type == typeof(DateTimeOffset) ? DateTimeOffset.Parse(s, culture) :
                Type == typeof(DateOnly) ? DateOnly.Parse(s, culture) :
                Type == typeof(TimeOnly) ? TimeOnly.Parse(s, culture) :
                Type == typeof(TimeSpan) ? TimeSpan.Parse(s, culture) :
                Type == typeof(Guid) ? Guid.Parse(s) :
                Type.IsEnum ? Enum.Parse(Type, s) : Convert.ChangeType(s, Type, culture);
            var failure = v switch
            {
                double d => CheckFloat(d, s, culture, requireRoundTrip),
                float f => CheckFloat(f, s, culture, requireRoundTrip),
                Half h => CheckFloat(h, s, culture, requireRoundTrip),
                _ => null
            };
            if (failure != null) return (default!, failure);
            if (Type.IsEnum && !Type.IsDefined(typeof(FlagsAttribute), false) && !Enum.IsDefined(Type, v!))
                return (default!, EditInputError.Format);
            // Decimal.Parse may silently discard significant fractional digits, including underflow to zero.
            if (v is decimal amount && LostPrecision(s.AsSpan().Trim(), culture, amount.Scale))
                return (default!, EditInputError.Inexact);
            return ((V)v!, null);
        }
        catch (OverflowException) { return (default!, EditInputError.Overflow); }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            return (default!, EditInputError.Format);
        }
    }

    private static EditInputError? CheckFloat<T>(T value, string input, CultureInfo culture, bool requireRoundTrip)
        where T : IFloatingPointIeee754<T>
    {
        if (T.IsInfinity(value)) return EditInputError.Overflow;
        if (T.IsNaN(value)) return EditInputError.Format;
        if (!requireRoundTrip && !T.IsZero(value)) return null;
        // Parsing to binary may already have discarded digits before an inverse conversion runs.
        // 「1.2300」と「123e-2」は同じ。逆変換の前に有効桁が落ちた入力は受け付けない。
        string roundTrip = value.ToString("R", culture);
        if (input == roundTrip) return null;
        return Magnitude(input, culture) == Magnitude(roundTrip, culture) ? null : EditInputError.Inexact;
    }

    // The parser already validated the signs and separators. Compare significant digits and
    // decimal position without rounding or narrowing exponents to the range of decimal.
    private static (string Digits, long Position) Magnitude(ReadOnlySpan<char> text, CultureInfo culture)
    {
        text = text.TrimEnd('\0').Trim();
        var format = culture.NumberFormat;
        if (text.StartsWith(format.NegativeSign, StringComparison.Ordinal)) text = text[format.NegativeSign.Length..];
        else if (text.StartsWith(format.PositiveSign, StringComparison.Ordinal)) text = text[format.PositiveSign.Length..];
        else if (text[0] == '-') text = text[1..]; // Some cultures also accept ASCII minus.
        int e = text.IndexOfAny('e', 'E');
        var mantissa = e < 0 ? text : text[..e];
        var separator = format.NumberDecimalSeparator;
        int point = mantissa.IndexOf(separator, StringComparison.Ordinal);
        var fraction = point < 0 ? default : mantissa[(point + separator.Length)..];
        var whole = point < 0 ? mantissa : mantissa[..point];
        string digits = string.Concat(whole, fraction).TrimStart('0');
        if (digits.Length == 0) return ("", 0);
        int exponent = e < 0 ? 0 : int.Parse(text[(e + 1)..], NumberStyles.Integer, culture);
        return (digits.TrimEnd('0'), (long)exponent + digits.Length - fraction.Length);
    }

    private static bool LostPrecision(ReadOnlySpan<char> value, CultureInfo culture, int scale)
    {
        int e = value.IndexOfAny('e', 'E');
        int exponent = 0;
        if (e >= 0)
        {
            exponent = int.Parse(value[(e + 1)..], NumberStyles.Integer, culture);
            value = value[..e];
        }
        var separator = culture.NumberFormat.NumberDecimalSeparator;
        int point = value.IndexOf(separator, StringComparison.Ordinal);
        int fraction = point < 0 ? 0 : value.Length - point - separator.Length;
        int trailing = 0;
        for (int i = value.Length - 1; i >= 0; i--)
        {
            if (value[i] == '0') trailing++;
            else if (char.IsAsciiDigit(value[i])) return (long)fraction - exponent - trailing > scale;
        }
        return false;
    }
}
