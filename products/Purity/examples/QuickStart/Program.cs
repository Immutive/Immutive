#nullable enable
using System;
using Immutive.Purity;

// These calculations take all their inputs from the caller.
internal static class Calculations
{
    // Whole dollars times an integer percentage gives cents.
    [Pure]
    public static long Tax(int price, int rate) => (long)price * rate;

    // Both times are minutes from the same starting point.
    [Pure]
    public static long Minutes(int start, int now) => (long)now - start;

    [Pure]
    public static string FullName(string first, string last) => first + " " + last;

    // Quantity has a separate range check. Only compute the integer unit price within that range.
    [Pure]
    public static bool CodeAndUnitFit(string? code, int q, int amount) =>
        !string.IsNullOrEmpty(code) && code.Length <= 8 && (q < 1 || q > 100 || amount / q <= 100);

    [Pure]
    public static bool MatchesCode(string a, string b, StringComparison mode) =>
        (mode == StringComparison.Ordinal || mode == StringComparison.OrdinalIgnoreCase)
        && string.Equals(a, b, mode);
}

internal static class Program
{
    public static void Main()
    {
        Console.WriteLine($"Tax: {Calculations.Tax(100, 8)} cents");
        Console.WriteLine($"Duration: {Calculations.Minutes(540, 1020)} minutes");
        Console.WriteLine($"Name: {Calculations.FullName("Ada", "Lovelace")}");
        Console.WriteLine($"Code and unit check: {Calculations.CodeAndUnitFit("PO-7", 2, 200)}");
    }
}
