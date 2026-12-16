using System.Collections.Immutable;
using System.Globalization;

namespace Immutive.StructuralView.Engine;

// 経路ごとに指定された設定だけを上書きし、表示順など他の設定は保つ。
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
    bool UseDefaults = true,
    bool UseMemberIds = false)
{
    internal ImmutableDictionary<ElementPlacement, ProjectionOverride> ElementPaths { get; init; } =
        ImmutableDictionary<ElementPlacement, ProjectionOverride>.Empty;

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
        if (!Members.IsEmpty && origin.Node.Segment is PathSegment.Member member &&
            (UseMemberIds ? member.PresentationOwner : member.DeclaringType) is { } owner &&
            Members.TryGetValue((owner, UseMemberIds ? member.Id : member.OriginalName), out var declared))
            rule = declared.Apply(rule);
        if (ElementPlacement.TryGet(ElementPaths, origin, out var element)) rule = element.Apply(rule);
        if (!Paths.IsEmpty && Paths.TryGetValue(origin.Path,out var exact)) rule = exact.Apply(rule);
        return rule;
    }
}
