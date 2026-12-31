using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

// A and B are units shipped from two warehouses. Even the largest sum fits Int32.
[GenerateInvariantFactory]
public sealed partial class Split
{
    [Range(0, 1_000_000_000)] public int A { get; }
    [Range(0, 1_000_000_000)] public int B { get; }

    [Invariant(nameof(A), nameof(B))]
    private static bool Requested(int a, int b) => a + b >= 1_000_000_001;

    [Invariant(nameof(A), nameof(B))]
    private static bool Available(int a, int b) => a + b <= 1_000_000_000;
}

// Reduce only the request by one unit.
[GenerateInvariantFactory]
public sealed partial class Relaxed
{
    [Range(0, 1_000_000_000)] public int A { get; }
    [Range(0, 1_000_000_000)] public int B { get; }

    [Invariant(nameof(A), nameof(B))]
    private static bool Requested(int a, int b) => a + b >= 1_000_000_000;

    [Invariant(nameof(A), nameof(B))]
    private static bool Available(int a, int b) => a + b <= 1_000_000_000;
}
