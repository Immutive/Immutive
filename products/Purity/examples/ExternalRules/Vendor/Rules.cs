using System;
using System.Runtime.CompilerServices;

namespace Vendor;

public static class Pricing
{
    public static int DefaultRate { get; set; }
    public static long Tax(int price) => Tax(price, DefaultRate);

    // Whole dollars times an integer percentage gives cents.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static long Tax(int price, int rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rate);
        return (long)price * rate;
    }
}

public enum CodeMode { Exact, IgnoreCase, CurrentCulture }

public static class Codes
{
    public static bool Match(string a, string b, CodeMode mode) =>
        string.Equals(a, b, mode switch
        {
            CodeMode.Exact => StringComparison.Ordinal,
            CodeMode.IgnoreCase => StringComparison.OrdinalIgnoreCase,
            CodeMode.CurrentCulture => StringComparison.CurrentCulture,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        });
}
