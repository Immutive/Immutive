using System.Collections.Immutable;
using System.Globalization;

namespace Immutive.StructuralView.Engine;

// 表示設定は名前・値・キーを別々に解決する。取得時に記録した既定値は変更しない。
internal sealed record PresentationOverride(
    Func<CultureInfo, string?>? Label = null,
    Func<object?, CultureInfo, string?>? Formatter = null,
    bool? UseDefaultLabel = null,
    bool? UseDefaultFormatter = null,
    Func<object?, CultureInfo, string?>? KeyFormatter = null,
    bool? UseDefaultKeyFormatter = null,
    Type? FormatterType = null,
    Type? KeyFormatterType = null,
    bool UseUICulture = false,
    PresentationOverride? Before = null,
    PresentationOverride? After = null)
{
    internal PresentationOverride Apply(PresentationOverride previous) => new(
        Label ?? previous.Label, Formatter ?? previous.Formatter,
        UseDefaultLabel ?? previous.UseDefaultLabel,
        UseDefaultFormatter ?? previous.UseDefaultFormatter,
        KeyFormatter ?? previous.KeyFormatter,
        UseDefaultKeyFormatter ?? previous.UseDefaultKeyFormatter,
        Formatter is not null ? FormatterType : previous.FormatterType,
        KeyFormatter is not null ? KeyFormatterType : previous.KeyFormatterType,
        Formatter is not null ? UseUICulture : previous.UseUICulture);

    internal PresentationOverride ForSide(ProjectionSide? side) => side switch
    {
        ProjectionSide.Before when Before is not null => Before.Apply(this),
        ProjectionSide.After when After is not null => After.Apply(this),
        _ => this
    };

    internal void ValidateFormatter(Type? type)
    {
        if (FormatterType is { } expected && type != expected)
            throw new InvalidOperationException($"Presentation formatter requires declared type {expected}; actual type is {type}.");
    }

    // 同一の経路でも、キーと値で別々の型・書式を扱う。
    internal PresentationOverride ForKey(bool inheritLabel = true) => new(
        Label: inheritLabel ? Label : null, Formatter: KeyFormatter,
        UseDefaultLabel: UseDefaultLabel, UseDefaultFormatter: UseDefaultKeyFormatter,
        FormatterType: KeyFormatterType);
}

internal sealed record PresentationRules(
    ImmutableDictionary<Type, PresentationOverride> Types,
    ImmutableDictionary<(Type Owner, string Member), PresentationOverride> Members,
    ImmutableDictionary<StructurePath, PresentationOverride> Paths,
    bool UseDefaults = true,
    ImmutableDictionary<(Type Owner, string Member), PresentationOverride>? Elements = null,
    ImmutableDictionary<(Type Owner, string Member), PresentationOverride>? Keys = null,
    Func<ProjectionOrigin, PresentationContext, string?>? FieldFormatter = null,
    bool UseMemberIds = false,
    string? NumberFormat = null,
    ProjectionSide? Side = null)
{
    internal ImmutableDictionary<ElementPlacement, PresentationOverride> ElementPaths { get; init; } =
        ImmutableDictionary<ElementPlacement, PresentationOverride>.Empty;

    internal static readonly PresentationRules Empty = new(
        ImmutableDictionary<Type, PresentationOverride>.Empty,
        ImmutableDictionary<(Type, string), PresentationOverride>.Empty,
        ImmutableDictionary<StructurePath, PresentationOverride>.Empty);
    private static readonly PresentationOverride Defaults = new(UseDefaultLabel: true, UseDefaultFormatter: true);
    private static readonly PresentationOverride NoDefaults = new(UseDefaultLabel: false, UseDefaultFormatter: false);

    internal PresentationOverride Resolve(ProjectionOrigin origin, bool key = false, bool validateFormatter = true)
    {
        var rule = UseDefaults ? Defaults : NoDefaults;
        var type = key && origin.Node.Segment is PathSegment.Key segment
            ? segment.KeyType : origin.Node switch
        {
            StructureNode.Scalar scalar => scalar.DeclaredType,
            StructureNode.Group group => group.DeclaredType,
            _ => null
        };
        if (type is not null && Types.TryGetValue(type, out var typed))
            rule = typed.ForSide(Side).Apply(rule);
        if (!Members.IsEmpty && origin.Node.Segment is PathSegment.Member member &&
            (UseMemberIds ? member.PresentationOwner : member.DeclaringType) is { } owner &&
            Members.TryGetValue((owner, UseMemberIds ? member.Id : member.OriginalName), out var declared))
            rule = declared.ForSide(Side).Apply(rule);

        // 平坦化されていても、キーの書式は元の親コレクションに対して解決する。
        if (origin.Node.Segment is PathSegment.Key or PathSegment.Index &&
            origin.Path.Parent?.LastSegment is PathSegment.Member collection &&
            (UseMemberIds ? collection.PresentationOwner : collection.DeclaringType) is { } collectionOwner)
        {
            if (key && UseMemberIds && Members.TryGetValue((collectionOwner, collection.Id), out var parent))
                rule = parent.ForSide(Side).ForKey(inheritLabel: false).Apply(rule);
            var scoped = key ? Keys : Elements;
            if (scoped is not null && scoped.TryGetValue((collectionOwner, collection.OriginalName), out var item))
                rule = item.Apply(rule);
        }
        if (ElementPlacement.TryGet(ElementPaths, origin, out var element))
        {
            var local = element.ForSide(Side);
            rule = (key ? local.ForKey() : local).Apply(rule);
        }
        if (!Paths.IsEmpty && Paths.TryGetValue(origin.Path, out var exact))
        {
            var local = exact.ForSide(Side);
            rule = (key ? local.ForKey() : local).Apply(rule);
        }
        if (validateFormatter) rule.ValidateFormatter(type);
        return rule;
    }
}
