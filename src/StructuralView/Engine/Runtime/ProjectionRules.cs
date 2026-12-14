using System.Collections.Immutable;
using System.Globalization;

namespace StructuralView.Engine;

// Sparse per-axis overrides let a path re-include a member without resetting
// its order or its collection display. This is an internal binding experiment.
internal sealed record ProjectionOverride(bool? Ignore = null, int? Order = null,
    bool? Flatten = null, bool? ComposeName = null, string? Separator = null,
    ProjectionShape? Shape = null, DisplayKeyRule? DisplayKey = null,
    bool ClearOrder = false, bool ClearDisplayKey = false,
    Func<CultureInfo,string?>? SeparatorProvider = null)
{
    internal ProjectionRule Apply(ProjectionRule rule) =>
        new(Ignore ?? rule.Ignore, ClearOrder ? null : Order ?? rule.Order, Flatten ?? rule.Flatten,
            ComposeName ?? rule.ComposeName, Separator ?? rule.Separator, Shape ?? rule.Shape,
            ClearDisplayKey ? null : DisplayKey ?? rule.DisplayKey,
             Separator is not null ? SeparatorProvider : rule.SeparatorProvider);
}

internal sealed record ProjectionRules(
    ImmutableDictionary<Type,ProjectionOverride> Types,
    ImmutableDictionary<(Type Owner,string Member),ProjectionOverride> Members,
    ImmutableDictionary<StructurePath,ProjectionOverride> Paths,
    bool UseDefaults = true)
{
    internal static readonly ProjectionRules Empty = new(
        ImmutableDictionary<Type,ProjectionOverride>.Empty,
        ImmutableDictionary<(Type,string),ProjectionOverride>.Empty,
        ImmutableDictionary<StructurePath,ProjectionOverride>.Empty);

    internal ProjectionRule Resolve(ProjectionOrigin origin)
    {
        var rule = new ProjectionRule(Separator:".");
        if (UseDefaults && origin.Node.Segment is PathSegment.Member { ProjectionDefaults: { } defaults })
            rule = defaults.Apply(rule);
        var type = origin.Node switch
        {
            StructureNode.Scalar s => s.DeclaredType,
            StructureNode.Group g => g.DeclaredType,
            _ => null
        };
        if (type is not null && Types.TryGetValue(type,out var typed)) rule = typed.Apply(rule);
        if (origin.Node.Segment is PathSegment.Member { DeclaringType: { } owner } member &&
            Members.TryGetValue((owner,member.OriginalName),out var declared)) rule = declared.Apply(rule);
        if (!Paths.IsEmpty && Paths.TryGetValue(origin.Path,out var exact)) rule = exact.Apply(rule);
        return rule;
    }
}
