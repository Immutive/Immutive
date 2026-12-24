using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace ClassControls;

// The same member types as the six record pairs, exposed as explicit getter-only properties.
[Immutable] public sealed class Team(double load, double[] capacity) { public double Load { get; } = load; public double[] Capacity { get; } = capacity; } // M
[Immutable] public sealed class FrozenTeam(double load, ImmutableArray<double> capacity) { public double Load { get; } = load; public ImmutableArray<double> Capacity { get; } = capacity; } // S
[Immutable] public sealed class Result(string office, ImmutableArray<Team> teams) { public string Office { get; } = office; public ImmutableArray<Team> Teams { get; } = teams; } // M
[Immutable] public sealed class FrozenResult(string office, ImmutableArray<FrozenTeam> teams) { public string Office { get; } = office; public ImmutableArray<FrozenTeam> Teams { get; } = teams; } // S
[Immutable] public sealed class StaffRoster(ImmutableDictionary<string, double[]> shifts) { public ImmutableDictionary<string, double[]> Shifts { get; } = shifts; } // M
[Immutable] public sealed class FrozenStaffRoster(ImmutableDictionary<string, ImmutableArray<double>> shifts) { public ImmutableDictionary<string, ImmutableArray<double>> Shifts { get; } = shifts; } // S
[Immutable] public sealed class WorkQueue(Queue<string> tickets) { public Queue<string> Tickets { get; } = tickets; } // M
[Immutable] public sealed class FrozenWorkQueue(ImmutableQueue<string> tickets) { public ImmutableQueue<string> Tickets { get; } = tickets; } // S
[Immutable] public sealed class Shipment(List<Guid> packages) { public List<Guid> Packages { get; } = packages; } // M
[Immutable] public sealed class FrozenShipment(ImmutableList<Guid> packages) { public ImmutableList<Guid> Packages { get; } = packages; } // S
[Immutable] public sealed class Payload(ImmutableList<byte[]> frames) { public ImmutableList<byte[]> Frames { get; } = frames; } // M
[Immutable] public sealed class FrozenPayload(ImmutableList<ImmutableArray<byte>> frames) { public ImmutableList<ImmutableArray<byte>> Frames { get; } = frames; } // S
