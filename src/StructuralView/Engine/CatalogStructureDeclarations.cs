namespace Immutive.StructuralView.Engine;

internal sealed partial class FieldCatalog<TSource>
{
    internal (FieldReference Reference, StructureFieldContract Contract)[] IncludeDeclarations(
        IEnumerable<(FieldReference Reference, StructureFieldContract Contract)> rules)
    {
        var graphs = structure.Graphs().Where(g => g.HasDeclaredContracts).ToArray();
        if (graphs.Length == 0) return [.. rules];
        var contracts = rules.ToDictionary(rule => rule.Reference, rule => rule.Contract);
        var configured = contracts.ToLookup(entry => entry.Key.CatalogId);
        foreach (var graph in graphs)
            graph.AddDeclarations(contracts, configured);
        return contracts.Select(entry => (entry.Key, entry.Value)).ToArray();
    }
}

internal sealed partial class SharedCatalogGraph
{
    // A path-specific override does not replace the declaration reached through
    // other paths. Visit its prefixes independently, then visit each remaining
    // node once. This leaves a finite witness even when a back edge points to
    // a node already processed under an override.
    internal void AddDeclarations(Dictionary<FieldReference, StructureFieldContract> contracts,
        ILookup<CatalogId, KeyValuePair<FieldReference, StructureFieldContract>> configured)
    {
        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (reference, contract) in configured[id])
        {
            if (ResolveField(reference, out var path)?.Member?.Identity.DeclaredContract is not { } declared ||
                declared == contract) continue;
            while (path.LastIndexOf('/') is >= 0 and var slash)
            {
                path = path[..slash];
                if (!prefixes.Add(path)) break;
            }
        }
        var seen = new HashSet<Node>();
        var queue = new Queue<(Node Node, string Path)>();
        queue.Enqueue((root, "auto:"));
        while (queue.TryDequeue(out var parent))
        {
            if (!prefixes.Contains(parent.Path) && !seen.Add(parent.Node)) continue;
            foreach (var edge in parent.Node.Children)
            {
                if (edge.Member?.Identity.DeclaredContract is { } declared)
                {
                    var name = edge.Member.FieldId ?? Append(parent.Path, edge.Segment);
                    contracts.TryAdd(new(id, new(name)), declared);
                }
                if (edge.Child.Children.Length != 0)
                    queue.Enqueue((edge.Child, Append(parent.Path, edge.Segment)));
            }
        }
    }
}
