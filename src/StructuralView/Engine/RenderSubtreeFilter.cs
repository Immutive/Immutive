namespace Immutive.StructuralView.Engine;

// A render-only filter. RelatedChange identifies a structural boundary
// without reconstructing it from display names or projected depth.
internal static class RenderSubtreeFilter
{
    // null means expanded, zero means collapsed, positive means depth-limited.
    internal static bool IsOmitted(ProjectedNode row,int? maxDepth)
    {
        ArgumentNullException.ThrowIfNull(row);
        if(maxDepth is <0)throw new ArgumentOutOfRangeException(nameof(maxDepth));
        if(maxDepth is null||row.DirectChange is not null||
            row.Source.RelatedChange is not {IsStructural:true} change||
            change is Change.Reordered)return false;
        return row.Origin.Path.Count-change.Path.Count>maxDepth.Value;
    }

    internal sealed record Selection(ComparisonRow[] Rows,Change[] OmittedEvents);

    internal static Selection Select(ProjectedComparison comparison,int? maxDepth,
        ComparisonRowOrder order=ComparisonRowOrder.After)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        if(maxDepth is <0)throw new ArgumentOutOfRangeException(nameof(maxDepth));
        var rows=new List<ComparisonRow>();
        var omitted=new HashSet<Change>(ReferenceEqualityComparer.Instance);
        foreach(var row in comparison.EnumerateRows(order))
        {
            bool b=row.Before is {} before&&IsOmitted(before,maxDepth);
            bool a=row.After is {} after&&IsOmitted(after,maxDepth);
            if(b)omitted.Add(row.Before!.Source.RelatedChange!);
            if(a)omitted.Add(row.After!.Source.RelatedChange!);
            if(!b&&!a){rows.Add(row);continue;}
            if((b||row.Before is null)&&(a||row.After is null))continue;
            // Do not reinterpret a suppressed side as an originally missing value.
            // Current structural descendants are one-sided; retain this guard
            // rather than silently changing the meaning if alignment evolves.
            throw new InvalidOperationException("Asymmetric suppression of a paired row.");
        }
        return new(rows.ToArray(),omitted.Count == 0 ? [] : comparison.Changes.Select(c=>c.Change).Where(omitted.Contains).ToArray());
    }
}
