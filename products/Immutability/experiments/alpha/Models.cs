using System;
using System.Collections.Generic;
using System.Collections.Immutable;

// One annotated type per line. The suffix is the reference label, independent of the analyzer.
// A sealed report can still alias a mutable daily capacity array in a team.
[Immutable] public sealed record Team(double Load, double[] Capacity); // M
[Immutable] public sealed record FrozenTeam(double Load, ImmutableArray<double> Capacity); // S
[Immutable] public sealed record Result(string Office, ImmutableArray<Team> Teams); // M
[Immutable] public sealed record FrozenResult(string Office, ImmutableArray<FrozenTeam> Teams); // S
[Immutable] public sealed record StaffRoster(ImmutableDictionary<string, double[]> Shifts); // M
[Immutable] public sealed record FrozenStaffRoster(ImmutableDictionary<string, ImmutableArray<double>> Shifts); // S
[Immutable] public sealed class DailyTraffic { public double[] Counts { get; } = [1]; } // M
[Immutable] public sealed class FrozenDailyTraffic { public ImmutableArray<double> Counts { get; } = [1]; } // S

// Task scheduling and queue ownership.
[Immutable] public sealed class Batch { public List<string> Tasks { get; } = []; } // M
[Immutable] public sealed class FrozenBatch { public ImmutableList<string> Tasks { get; } = []; } // S
[Immutable] public sealed class Limits { public decimal Allowance { get; set; } } // M
[Immutable] public sealed class FrozenLimits { public decimal Allowance { get; init; } } // S
[Immutable] public sealed class Counter { public int Accepted; } // M
[Immutable] public sealed class FrozenCounter { public readonly int Accepted = 1; } // S
[Immutable] public sealed record WorkQueue(Queue<string> Tickets); // M
[Immutable] public sealed record FrozenWorkQueue(ImmutableQueue<string> Tickets); // S

// Inventory and event processing.
[Immutable] public sealed class Inventory { public Dictionary<string, int> Stock { get; } = []; } // M
[Immutable] public sealed class FrozenInventory { public ImmutableDictionary<string, int> Stock { get; } = ImmutableDictionary<string, int>.Empty; } // S
[Immutable] public sealed class Ledger { private int count; public int Next() => ++count; } // M
[Immutable] public sealed class FrozenLedger { private readonly int count = 0; public int Next() => count + 1; } // S
[Immutable] public sealed record Shipment(List<Guid> Packages); // M
[Immutable] public sealed record FrozenShipment(ImmutableList<Guid> Packages); // S
[Immutable] public sealed record Payload(ImmutableList<byte[]> Frames); // M
[Immutable] public sealed record FrozenPayload(ImmutableList<ImmutableArray<byte>> Frames); // S

// The declaration alone does not identify the concrete representation.
[Immutable] public sealed record ShiftView(IReadOnlyList<double> Values); // U
[Immutable] public sealed class Export { public object Format { get; init; } = "csv"; } // U
[Immutable] public sealed class WorkerInfo { public IReadOnlyDictionary<string, string> Labels { get; init; } = ImmutableDictionary<string, string>.Empty; } // U
[Immutable] public sealed record Preference<T>(T Configuration); // U

// Different policies: static checks need not capture these semantic or lifetime properties.
[Immutable] public sealed class Memo { private string cache; public string Label => cache ??= "ok"; } // X
[Immutable] public sealed class LiveClock { public DateTime Timestamp => DateTime.UtcNow; } // X
[Immutable] public sealed class Publication { public Publication(Action<Publication> register) => register(this); } // X
[Immutable] public sealed class OwnedHours { private readonly double[] data; public OwnedHours(double[] source) => data = (double[])source.Clone(); public double At(int index) => data[index]; } // X
