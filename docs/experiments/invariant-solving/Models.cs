using System;
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

// Feasibility alone does not require making progress.
[GenerateInvariantFactory]
public sealed partial class Grant
{
    [Range(0, 100)] public int Stock { get; }
    [Range(0, 100)] public int Requested { get; }
    [Range(0, 100)] public int Granted { get; }

    [Invariant(nameof(Granted), nameof(Stock), nameof(Requested))]
    private static bool Fits(int n, int stock, int requested) => n <= stock && n <= requested;
}

// A stronger contract specifies the post-state and requires progress whenever possible.
[GenerateInvariantFactory]
public sealed partial class Dispatch
{
    [Range(0, 100)] public int Stock { get; }
    [Range(0, 100)] public int Requested { get; }
    [Range(0, 100)] public int Granted { get; }
    [Range(0, 100)] public int Remaining { get; }

    [Invariant(nameof(Granted), nameof(Stock), nameof(Requested))]
    private static bool Fits(int n, int stock, int requested) => n <= stock && n <= requested;

    [Invariant(nameof(Remaining), nameof(Stock), nameof(Granted))]
    private static bool Balance(int after, int before, int n) => after == before - n;

    [Invariant(nameof(Granted), nameof(Stock), nameof(Requested))]
    private static bool Complete(int n, int stock, int requested) => n == stock || n == requested;
}

[GenerateInvariantFactory]
public sealed partial class Window
{
    [Range(0, 60)] public int Deadline { get; }
    [Range(1, 60)] public int Duration { get; }
    [Range(0, 60)] public int Start { get; }

    [Invariant(nameof(Start), nameof(Duration), nameof(Deadline))]
    private static bool Fits(int start, int length, int end) => start + length <= end;
}

// Half-open intervals. The resource is unavailable during [25, 35).
[GenerateInvariantFactory]
public sealed partial class Slot
{
    [Range(0, 60)] public int Earliest { get; }
    [Range(0, 60)] public int Deadline { get; }
    [Range(1, 60)] public int Duration { get; }
    [Range(0, 60)] public int Start { get; }

    [Invariant(nameof(Start), nameof(Duration), nameof(Earliest), nameof(Deadline))]
    private static bool Fits(int start, int length, int earliest, int end)
        => earliest <= start && start + length <= end;

    [Invariant(nameof(Start), nameof(Duration))]
    private static bool Open(int start, int length) => start >= 35 || start + length <= 25;
}

// Preserve the difference between C# unchecked arithmetic and mathematical integers.
[GenerateInvariantFactory]
public sealed partial class Wrapped
{
    [Range(0, int.MaxValue)] public int Counter { get; }
    [Range(0, 10)] public int Limit { get; }

    [Invariant(nameof(Counter), nameof(Limit))]
    private static bool Fits(int n, int limit) => unchecked(n + 1) <= limit;
}

[GenerateInvariantFactory]
public sealed partial class Opaque
{
    [Range(0, 60)] public int Deadline { get; }
    [Range(1, 60)] public int Duration { get; }
    [Range(0, 60)] public int Start { get; }

    [Invariant(nameof(Start), nameof(Duration), nameof(Deadline))]
    private static bool Fits(int start, int length, int end) => Math.Abs(start + length) <= end;
}
