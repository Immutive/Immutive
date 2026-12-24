using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace ClassControls;

// The same member types as the six record pairs, exposed as explicit getter-only properties.
[Immutable] public sealed class Peak(double area, double[] spectrum) { public double Area { get; } = area; public double[] Spectrum { get; } = spectrum; } // M
[Immutable] public sealed class FrozenPeak(double area, ImmutableArray<double> spectrum) { public double Area { get; } = area; public ImmutableArray<double> Spectrum { get; } = spectrum; } // S
[Immutable] public sealed class Result(string sample, ImmutableArray<Peak> peaks) { public string Sample { get; } = sample; public ImmutableArray<Peak> Peaks { get; } = peaks; } // M
[Immutable] public sealed class FrozenResult(string sample, ImmutableArray<FrozenPeak> peaks) { public string Sample { get; } = sample; public ImmutableArray<FrozenPeak> Peaks { get; } = peaks; } // S
[Immutable] public sealed class Calibration(ImmutableDictionary<string, double[]> curves) { public ImmutableDictionary<string, double[]> Curves { get; } = curves; } // M
[Immutable] public sealed class FrozenCalibration(ImmutableDictionary<string, ImmutableArray<double>> curves) { public ImmutableDictionary<string, ImmutableArray<double>> Curves { get; } = curves; } // S
[Immutable] public sealed class WorkQueue(Queue<string> samples) { public Queue<string> Samples { get; } = samples; } // M
[Immutable] public sealed class FrozenWorkQueue(ImmutableQueue<string> samples) { public ImmutableQueue<string> Samples { get; } = samples; } // S
[Immutable] public sealed class Shipment(List<Guid> packages) { public List<Guid> Packages { get; } = packages; } // M
[Immutable] public sealed class FrozenShipment(ImmutableList<Guid> packages) { public ImmutableList<Guid> Packages { get; } = packages; } // S
[Immutable] public sealed class Payload(ImmutableList<byte[]> frames) { public ImmutableList<byte[]> Frames { get; } = frames; } // M
[Immutable] public sealed class FrozenPayload(ImmutableList<ImmutableArray<byte>> frames) { public ImmutableList<ImmutableArray<byte>> Frames { get; } = frames; } // S
