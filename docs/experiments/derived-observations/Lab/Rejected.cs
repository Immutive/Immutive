#if NEGATIVE
using System.Collections.Immutable;

// Suppression cannot grant permission to omit an evaluation.
#pragma warning disable PURE001, PURE002, PURE003, PURE005
[Derive] internal static partial class Clock
{
    public static bool Risk(ImmutableArray<Bill> xs) =>
        !xs.IsDefault && xs.Any(x => x.Days > Environment.TickCount);
}
[Derive] internal static partial class Throw
{
    public static bool Risk(ImmutableArray<Bill> xs) =>
        !xs.IsDefault && xs.Any(x => x.Yen / x.Days > 1);
}
[Derive] internal static partial class BeyondGrammar
{
    public static bool Risk(ImmutableArray<Bill> xs) =>
        !xs.IsDefault && xs.Any(x => Math.Max(x.Yen, 0) > 100);
}
[Derive] internal static partial class Uninitialized
{
    public static bool Risk(ImmutableArray<Bill> xs) => xs.Any(x => x.Flag);
}
#endif

#if NEGATIVE
internal readonly record struct ClockReading(int Day)
{
    public bool Recent => Day > Environment.TickCount;
}
[Derive] internal static partial class Hidden
{
    public static bool Risk(ImmutableArray<ClockReading> xs) =>
        !xs.IsDefault && xs.Any(x => x.Recent);
}
#endif
