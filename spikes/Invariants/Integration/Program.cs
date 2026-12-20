using Immutive.Invariants;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

var original = DeliveryWindow.Create(10, 20);
var schema = DeliveryWindow.StructureSchema;
var session = schema.BeginEdit(original);
int saves = 0;
Task<DeliveryWindow?> Save(DeliveryWindow value, CancellationToken token)
{
    saves++;
    return Task.FromResult<DeliveryWindow?>(value);
}
if (!schema.Validate(original).IsValid) throw new Exception("Valid snapshot");
session.Fields.Start.Set(30);
if (session.Validation?.Issues is not [{ Code: "InvalidRange", Targets: ["$/Start", "$/End"] }])
    throw new Exception("Draft targets");
if (await session.CommitAsync(Save) || saves != 0) throw new Exception("Invalid commit");
if (session.TryBuild(out _, out var error) || error is not InvariantException)
    throw new Exception("Invalid build");
session.Fields.End.Set(40);
if (!await session.CommitAsync(Save) || saves != 1 || session.Original is not { Start: 30, End: 40 } ||
    original.Start != 10 || original.End != 20) throw new Exception("Corrected commit");
session.Fields.Start.Set(-1);
if (session.Validation?.Issues is not [{ Code: "NonNegative" }] || await session.CommitAsync(Save))
    throw new Exception("Single member");
Console.WriteLine("Snapshot / invalid draft / TryBuild / repair / commit / original passed");
