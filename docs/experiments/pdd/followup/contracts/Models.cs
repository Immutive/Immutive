using Immutive.Invariants;
using System.ComponentModel.DataAnnotations;

[GenerateInvariantFactory]
public sealed partial class Slots
{
    [Range(1, 64)] public int Capacity { get; }
    [Range(1, 64)] public int Used { get; }
    public bool Paused { get; }

    [Invariant(nameof(Used), nameof(Capacity), Code = "Fits")]
    static bool Inside(int n, int limit) => n <= limit;

    [Invariant(nameof(Paused), nameof(Used))]
    static bool Idle(bool pause, int n) => !pause || n == 1;

    public static int Increment(int n) => unchecked(n + 1);
    public static int Reset(int n) => 1;
}

[GenerateInvariantFactory]
public sealed partial class Shipment
{
    [Range(1, 8)] public int Ordered { get; }
    [Range(1, 8)] public int Packed { get; }
    [Invariant(nameof(Ordered), nameof(Packed))]
    static bool CanShip(int x, int y) => x >= y;
}

[GenerateInvariantFactory]
public sealed partial class Counter
{
    [Range(0, int.MaxValue)] public int Value { get; }
    public static int Increment(int n) => unchecked(n + 1);
}
