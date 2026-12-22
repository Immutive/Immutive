using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Checkout;
using Immutive.StructuralView;

[assembly: StructureDisplayResource(typeof(Labels))]

namespace Checkout;

public static class Labels;

#if EDITING
[GenerateStructureEdits]
#endif
// <snippet model>
[GenerateStructureSchema("service")]
public sealed record Service(
    string Name, ImmutableArray<Route> Routes);

public sealed record Route(
    [property: StructureSchemaKey] string Id,
    string Path,
    Policy Policy);

public sealed record Policy(
    [property: Range(1, 600000)] int TimeoutMs, Retry Retry);
public sealed record Retry(
    [property: Range(1, 5)] int MaxAttempts);
// </snippet>
