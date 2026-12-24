using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Operations;

// Configuration snapshots shared across requests. Each M row has a matching S repair.
[Immutable] public sealed record Endpoints(string[] Hosts); // M
[Immutable] public sealed record FixedEndpoints(ImmutableArray<string> Hosts); // S
[Immutable] public sealed record Deployment(ImmutableDictionary<string, Endpoints> Regions); // M
[Immutable] public sealed record FixedDeployment(ImmutableDictionary<string, FixedEndpoints> Regions); // S
[Immutable] public sealed class RetryPolicy { public int Attempts { get; set; } = 2; } // M
[Immutable] public sealed class FixedRetryPolicy { public int Attempts { get; init; } = 2; } // S

// Editing history. Appending a new revision must not change older snapshots.
[Immutable] public sealed record Revision(Guid Id, List<string> Tags); // M
[Immutable] public sealed record FixedRevision(Guid Id, ImmutableList<string> Tags); // S
[Immutable] public sealed record History(ImmutableStack<Revision> Undo); // M
[Immutable] public sealed record FixedHistory(ImmutableStack<FixedRevision> Undo); // S
[Immutable] public sealed class AuditTrail { public Dictionary<int, string> Changes { get; } = new() { [1] = "add" }; } // M
[Immutable] public sealed class FixedAuditTrail { public ImmutableDictionary<int, string> Changes { get; } = ImmutableDictionary<int, string>.Empty.Add(1, "add"); } // S
