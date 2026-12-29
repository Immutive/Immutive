using System;
using Immutive.Purity;

// Both calculations take all their inputs from the caller.
internal static class Calculations
{
    // Whole dollars times an integer percentage gives cents.
    [Pure]
    public static long Tax(int price, int rate) => (long)price * rate;

    // Both times are minutes from the same starting point.
    [Pure]
    public static long Minutes(int start, int now) => (long)now - start;
}

internal static class Program
{
    public static void Main()
    {
        Console.WriteLine($"Tax: {Calculations.Tax(100, 8)} cents");
        Console.WriteLine($"Duration: {Calculations.Minutes(540, 1020)} minutes");
    }
}
