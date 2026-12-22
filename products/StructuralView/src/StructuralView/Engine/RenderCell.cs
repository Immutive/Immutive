namespace Immutive.StructuralView.Engine;

// Keep the semantic state independent of the formatted text. A user value
// equal to a localized status label is still an ordinary value.
internal enum RenderCellKind { Value, Null, EmptyString, Group, EmptyGroup, Missing, NotProjected }

internal readonly record struct RenderCell(RenderCellKind Kind,string? Text)
{
    internal static RenderCell From(ProjectedNode? row,StructureNode? original,
        PresentationContext context,PresentationConfiguration? configuration=null)
    {
        ArgumentNullException.ThrowIfNull(context);
        if(row is null)return new(original is null?RenderCellKind.Missing:RenderCellKind.NotProjected,null);
        // Synthetic map entry is a group even if the origin is scalar.
        if(row.Role==ProjectionRole.MapEntry)return new(RenderCellKind.Group,null);
        if(row.Role==ProjectionRole.Node&&row.Origin.Node is StructureNode.Group group)
            return new(group.Children.Count==0?RenderCellKind.EmptyGroup:RenderCellKind.Group,null);
        object? value=row.Value;
        var kind=value is null?RenderCellKind.Null:
            value is string {Length:0}?RenderCellKind.EmptyString:RenderCellKind.Value;
        return new(kind,row.GetDisplayValue(context,configuration));
    }
}

internal readonly record struct RenderCellPair(RenderCell Before,RenderCell After,bool HasDisplayCollision)
{
    internal static RenderCellPair From(ComparisonRow row,PresentationContext context,
        PresentationConfiguration? before=null,PresentationConfiguration? after=null,
        PresentationContext? afterContext=null, RenderedSide? left=null, RenderedSide? right=null)
    {
        ArgumentNullException.ThrowIfNull(row);
        var source=(row.After??row.Before)!.Source;
        var b = left is not null && row.Before is { } prior ? left.Lookup(prior).Cell
            : RenderCell.From(row.Before,source.Before,context,before);
        var a = right is not null && row.After is { } current ? right.Lookup(current).Cell
            : RenderCell.From(row.After,source.After,afterContext??context,after);
        // Use the already computed strings; never format an absent side,
        // synthetic key row, or non-scalar structural boundary.
        bool collision=row.Before is {Role:ProjectionRole.Node,Origin.Node:StructureNode.Scalar}
            &&row.After is {Role:ProjectionRole.Node,Origin.Node:StructureNode.Scalar,DirectChange:Change.Modified}
            &&b.Text is not null&&StringComparer.Ordinal.Equals(b.Text,a.Text);
        return new(b,a,collision);
    }
}
