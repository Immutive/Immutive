using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Checkout;
using Immutive.StructuralView;

[assembly: StructureDisplayResource(typeof(Labels))]

namespace Checkout;

public static class Labels;

// <snippet model>
public sealed record Retry(
    [property: Range(1, 5)] int MaxAttempts);
public sealed record Policy(
    [property: Range(1, 600000)] int TimeoutMs, Retry Retry);

public sealed record Route(
    [property: StructureSchemaKey] string Id,
    string Path,
    Policy Policy);

[GenerateStructureSchema("service")]
public sealed partial record Service(
    string Name, ImmutableArray<Route> Routes);
// </snippet>

#if EDITING
[GenerateStructureEdits]
public sealed partial record Service;
#endif
