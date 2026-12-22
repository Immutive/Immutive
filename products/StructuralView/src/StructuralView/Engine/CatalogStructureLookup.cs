namespace Immutive.StructuralView.Engine;

internal sealed partial class CatalogStructure
{
    // Reuse the validated graph and its existing automatic-path resolver.
    // Pinned identities are uncommon and resolved by the same finite walk as auditing.
    internal Field? FindField(FieldReference reference)
    {
        var source = Sources.SingleOrDefault(s => s.Id == reference.CatalogId);
        if (source is null) return null;
        Field? field;
        if (Automatic(source, reference.FieldId.Value, out var parent) is { } node)
            field = Describe(node, parent);
        else
        {
            var fields = new Dictionary<FieldReference, Field>();
            Collect(source, null, fields, new(), null);
            field = fields.GetValueOrDefault(reference);
        }
        if (field is null) return null;
        var contract = Contracts.SingleOrDefault(c => c.Reference == reference);
        return field with { UnitId = contract?.UnitId, CalculationId = contract?.CalculationId };
    }
}
