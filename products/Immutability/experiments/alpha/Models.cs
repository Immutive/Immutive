using System;
using System.Collections.Generic;
using System.Collections.Immutable;

// One annotated type per line. The suffix is the reference label, independent of the analyzer.
// LC-MS: a sealed report can still alias a mutable spectrum through a peak.
[Immutable] public sealed record Peak(double Area, double[] Spectrum); // M
[Immutable] public sealed record FrozenPeak(double Area, ImmutableArray<double> Spectrum); // S
[Immutable] public sealed record Result(string Sample, ImmutableArray<Peak> Peaks); // M
[Immutable] public sealed record FrozenResult(string Sample, ImmutableArray<FrozenPeak> Peaks); // S
[Immutable] public sealed record Calibration(ImmutableDictionary<string, double[]> Curves); // M
[Immutable] public sealed record FrozenCalibration(ImmutableDictionary<string, ImmutableArray<double>> Curves); // S
[Immutable] public sealed class Chromatogram { public double[] Counts { get; } = [1]; } // M
[Immutable] public sealed class FrozenChromatogram { public ImmutableArray<double> Counts { get; } = [1]; } // S

// Sample tracking and quality control.
[Immutable] public sealed class Batch { public List<string> Vials { get; } = []; } // M
[Immutable] public sealed class FrozenBatch { public ImmutableList<string> Vials { get; } = []; } // S
[Immutable] public sealed class Limits { public decimal Tolerance { get; set; } } // M
[Immutable] public sealed class FrozenLimits { public decimal Tolerance { get; init; } } // S
[Immutable] public sealed class Counter { public int Accepted; } // M
[Immutable] public sealed class FrozenCounter { public readonly int Accepted = 1; } // S
[Immutable] public sealed record WorkQueue(Queue<string> Samples); // M
[Immutable] public sealed record FrozenWorkQueue(ImmutableQueue<string> Samples); // S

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
[Immutable] public sealed record TraceView(IReadOnlyList<double> Values); // U
[Immutable] public sealed class Export { public object Format { get; init; } = "csv"; } // U
[Immutable] public sealed class SampleInfo { public IReadOnlyDictionary<string, string> Labels { get; init; } = ImmutableDictionary<string, string>.Empty; } // U
[Immutable] public sealed record Instrument<T>(T Configuration); // U

// Different policies: static checks need not capture these semantic or lifetime properties.
[Immutable] public sealed class Memo { private string cache; public string Label => cache ??= "ok"; } // X
[Immutable] public sealed class LiveClock { public DateTime Timestamp => DateTime.UtcNow; } // X
[Immutable] public sealed class Publication { public Publication(Action<Publication> register) => register(this); } // X
[Immutable] public sealed class OwnedTrace { private readonly double[] data; public OwnedTrace(double[] source) => data = (double[])source.Clone(); public double At(int index) => data[index]; } // X
