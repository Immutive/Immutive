#if NEGATIVE
using Immutive.Purity;

// Compile with -p:DefineConstants=NEGATIVE. Every class must be refused.
[Observe] internal static class Hidden
{
    internal static int Limit = 8;
    [Pure] internal static bool Risk(Order x) => x.DaysLate > Limit;
}

[Observe] internal static class Dividing
{
    [Pure] internal static bool Risk(Order x) => x.Yen / x.DaysLate > 1;
}

[Observe] internal static class External
{
    [Pure] internal static bool Risk(Order x) => Math.Max(x.Yen, 0) > 100;
}

[Observe] internal static class Unsupported
{
    [Pure] internal static bool Risk(Order x) => x.Yen > x.DaysLate;
}

[Observe] internal static class UnsupportedPure
{
    [Pure] internal static bool Risk(Order x) => x.Yen % 2 == 0;
}

[Observe] internal static class AccidentalProduct
{
    [Pure] internal static bool Any(Wide w) => w.Flag && w.B && w.C && w.D && w.E && w.F &&
        w.G && w.H && w.I && w.J && w.K && w.L && w.M;
}
internal readonly record struct Wide(bool Flag, bool B, bool C, bool D, bool E, bool F,
    bool G, bool H, bool I, bool J, bool K, bool L, bool M);
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
internal readonly record struct Alias(
    [field: System.Runtime.InteropServices.FieldOffset(0)] int X,
    [field: System.Runtime.InteropServices.FieldOffset(0)] int Y);
[Observe] internal static class Overlap
{
    [Pure] public static bool A(Alias x) => x.X > 0;
    [Pure] public static bool B(Alias x) => x.Y > 0;
}
#endif
