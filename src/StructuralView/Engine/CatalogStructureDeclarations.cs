namespace Immutive.StructuralView.Engine;

// One export owns its working set. The entries supplied by the schema take
// precedence over the declaration at the same placement.
internal sealed class CatalogDeclarationContracts
{
    internal Dictionary<FieldReference, StructureFieldContract> Fields { get; }
    internal ILookup<CatalogId, KeyValuePair<FieldReference, StructureFieldContract>> Configured { get; }

    internal CatalogDeclarationContracts(IEnumerable<(FieldReference Reference, StructureFieldContract Contract)> rules)
    {
        Fields = rules.ToDictionary(r => r.Reference, r => r.Contract);
        Configured = Fields.ToLookup(entry => entry.Key.CatalogId);
    }

    internal IEnumerable<CatalogStructure.Contract> Structural() =>
        Fields.Where(entry => entry.Value.UnitId is not null || entry.Value.CalculationId is not null)
            .Select(entry => new CatalogStructure.Contract(entry.Key, entry.Value.UnitId, entry.Value.CalculationId));
}

internal sealed partial class SharedCatalogGraph
{
    // Give each prefix leading to a contract override its own occurrence in
    // the exported graph. Reuse the original nodes everywhere else. This also
    // separates an explicitly cleared contract from a shared declaration.
    private HashSet<string>? OverridePrefixes(CatalogDeclarationContracts? contracts)
    {
        if (contracts is null) return null;
        HashSet<string>? prefixes = null;
        foreach (var (reference, contract) in contracts.Configured[id])
        {
            if (ResolveField(reference, out var path)?.Member is not { } member ||
                member.Identity.DeclaredContract == contract) continue;
            while (path.LastIndexOf('/') is >= 0 and var slash)
            {
                path = path[..slash];
                if (!(prefixes ??= new(StringComparer.Ordinal)).Add(path)) break;
            }
        }
        return prefixes;
    }
}
