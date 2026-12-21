namespace Immutive.StructuralView.Engine;

// Resolve each visible segment once on its own side, including synthetic
// MapEntry children whose origin points to the same physical map value.
internal sealed record RenderedSide(RenderLabelSet Labels, PathFormatConfiguration Format,
    Func<ProjectedNode, (string Name, RenderCell Cell)> Lookup,
    Func<ProjectedNode, string?>? CounterpartName = null);

internal sealed class RenderPaths(PresentationContext context,
    PresentationConfiguration? configuration, RenderLabelSet labels, PathFormatConfiguration format,
    RenderedSide? rendered = null)
{
    // Scratch space belongs to one side of one render, never to the projection.
    private RenderPathIndex.Entry[] segments = [];
    private string[] names = [];

    private string Name(RenderPathIndex.Entry entry)
    {
        if (entry.DisplaySegment is { } cached) return cached;
        var row = entry.Row;
        if (rendered is not null) return entry.DisplaySegment = rendered.Lookup(row).Name;
        var name = row.Role switch
        {
            ProjectionRole.MapEntry => row.Index!.Value.ToString(context.Culture),
            ProjectionRole.MapKey => labels.Key,
            _ when entry.Parent?.Row.Role == ProjectionRole.MapEntry => labels.Value,
            _ when row.Origin.Node.Segment is PathSegment.Key or PathSegment.Index =>
                row.GetDisplayKey(context, configuration) ?? row.GetDisplayName(context, configuration),
            _ => row.GetDisplayName(context, configuration)
        };
        name = format.SegmentPrefix + name + format.SegmentSuffix;
        entry.DisplaySegment = name;
        return name;
    }

    internal string Path(RenderPathIndex.Entry entry, int skip = 0)
    {
        if (entry.Depth == 0) return (rendered?.Labels ?? labels).Root;
        if (skip >= entry.Depth - 1) return Name(entry);
        int count = entry.Depth - skip;
        if (segments.Length < count)
        {
            int capacity = Math.Max(count, Math.Max(4, segments.Length * 2));
            segments = new RenderPathIndex.Entry[capacity];
            names = new string[capacity];
        }
        entry.CopySegments(segments.AsSpan(0, count));
        for (int i = 0; i < count; i++) names[i] = Name(segments[i]);
        return string.Join((rendered?.Format ?? format).Separator, names, 0, count);
    }

    internal static RenderPathIndex.Entry Group(RenderPathIndex.Entry entry, int depth)
    {
        var group = entry;
        if (group.Row.Role != ProjectionRole.MapEntry &&
            (group.Row.Role == ProjectionRole.MapKey || group.Row.Origin.Node is StructureNode.Scalar))
            group = group.Parent ?? group;
        while (group.Depth > depth) group = group.Parent!;
        return group;
    }
}
