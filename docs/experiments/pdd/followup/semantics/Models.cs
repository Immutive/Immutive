using System.Collections.Immutable;
using Immutive.Immutability;
using Immutive.Purity;

[Immutable] sealed record Sample(int[] Data);
[Immutable] sealed record Log(ImmutableArray<Sample> Rows);
[Immutable] sealed record Window(IReadOnlyList<int> Data);

#if TRUSTED
[AssumeImmutable]
#else
[Immutable]
#endif
sealed record VendorSample(int[] Data);
[Immutable] sealed record Imported(ImmutableArray<VendorSample> Rows);
[Immutable] sealed record Frozen(ImmutableArray<int> Data);

static class Ambient { public static int Reserved = 1; }

static class Quota
{
#if INITIALIZER
    public static readonly int LoadedAt = Environment.TickCount;
#endif
    // Each term is total. Deliberately evaluate every term in this small IL subset.
    [Pure] public static bool Allowed(int total, int held, int ask) =>
        (held >= 0) & (held <= total) & (ask >= 0) & (ask <= unchecked(total - held));

    [Pure] public static bool Conserved(int total, int held, int ask, int left) =>
        (left >= 0) & (unchecked(held + ask + left) == total);

    [Pure] public static int Remaining(int total, int held, int ask) => total - held - ask;
    [Pure] public static int Combined(int total, int held, int ask) => total - (held + ask);
    [Pure] public static int OmitHeld(int total, int held, int ask) => total - ask;
    [Pure] public static int Reversed(int total, int held, int ask) => total - held + ask;
    [Pure] public static int Library(int total, int held, int ask) => Math.Min(total, total - held - ask);

    [Pure] public static int Hidden(int total, int held, int ask) => total - Ambient.Reserved - ask;
    [Pure] public static int External(int total, int held, int ask) => Math.Sign(total - held - ask);
}

static class Price
{
    [Pure] public static int AddFirst(int price, int fee, int units) => checked(price + fee + 60 / units);
    [Pure] public static int DivideFirst(int price, int fee, int units) => checked(60 / units + (price + fee));
}

// Permission for exactly one write by the buffer owner. Other aliases remain out of scope.
static class Reuse
{
    [Pure] public static bool Separate(int start, int length, int write) =>
        (write < start) | (start + length <= write);

    [Pure] public static bool WrongEdge(int start, int length, int write) =>
        (write <= start) | (start + length <= write);
}
