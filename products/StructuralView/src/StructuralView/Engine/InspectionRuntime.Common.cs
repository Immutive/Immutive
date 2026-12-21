namespace Immutive.StructuralView.Engine;

internal static partial class InspectionRuntime
{
    // Native value comparers supply defaults for scalar projection only.
    // A native collection policy never changes the declared decomposition.
    private static IEqualityComparer<T> EffectiveValueComparer<T>(IEqualityComparer<T> comparer, bool scalar)
        => scalar ? comparer : EqualityComparer<T>.Default;

    // Native sets may contain null keys. Preserve them without a sentinel.
    private readonly record struct SetKey<T>(T Value);
    // Enumerate set bits in ascending bit order, including unnamed bits.
    // The generator supplies width-normalized bits and a typed conversion.
    internal static ulong TakeLowestBit(ref ulong bits)
    {
        var bit = bits & unchecked(0UL - bits);
        bits &= bits - 1;
        return bit;
    }

}
