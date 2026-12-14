using System.Collections.Immutable;
using System.Globalization;

namespace StructuralView.Engine;

// Internal feasibility model; no public setting contract is established here.
// Each axis is resolved independently. The snapshot's captured defaults are
// never mutated; a rendering operation may ignore them for that origin.
internal sealed record PresentationOverride(
    Func<CultureInfo,string?>? Label = null,
    Func<object?,CultureInfo,string?>? Formatter = null,
    bool? UseDefaultLabel = null,
    bool? UseDefaultFormatter = null,
    Func<object?,CultureInfo,string?>? KeyFormatter = null,
    bool? UseDefaultKeyFormatter = null,
    Type? FormatterType = null,
    Type? KeyFormatterType = null)
{
    internal PresentationOverride Apply(PresentationOverride previous) => new(
        Label ?? previous.Label, Formatter ?? previous.Formatter,
        UseDefaultLabel ?? previous.UseDefaultLabel,
        UseDefaultFormatter ?? previous.UseDefaultFormatter,
        KeyFormatter ?? previous.KeyFormatter,
        UseDefaultKeyFormatter ?? previous.UseDefaultKeyFormatter,
        Formatter is not null ? FormatterType : previous.FormatterType,
        KeyFormatter is not null ? KeyFormatterType : previous.KeyFormatterType);

    internal void ValidateFormatter(Type? type)
    {
        if (FormatterType is { } expected && type != expected)
            throw new InvalidOperationException($"Presentation formatter requires declared type {expected}; actual type is {type}.");
    }

    // Key and value cells may originate at the same comparison path.
    // A scoped value formatter must never receive a key of another type.
    internal PresentationOverride ForKey() => new(
        Label: Label, Formatter: KeyFormatter,
        UseDefaultLabel: UseDefaultLabel, UseDefaultFormatter: UseDefaultKeyFormatter,
        FormatterType: KeyFormatterType);
}

internal sealed record PresentationRules(
    ImmutableDictionary<Type,PresentationOverride> Types,
    ImmutableDictionary<(Type Owner,string Member),PresentationOverride> Members,
    ImmutableDictionary<StructurePath,PresentationOverride> Paths,
    bool UseDefaults = true,
    ImmutableDictionary<(Type Owner,string Member),PresentationOverride>? Elements = null,
    ImmutableDictionary<(Type Owner,string Member),PresentationOverride>? Keys = null,
    Func<ProjectionOrigin,PresentationContext,string?>? FieldFormatter = null)
{
    internal static readonly PresentationRules Empty = new(
        ImmutableDictionary<Type,PresentationOverride>.Empty,
        ImmutableDictionary<(Type,string),PresentationOverride>.Empty,
        ImmutableDictionary<StructurePath,PresentationOverride>.Empty);

    internal PresentationOverride Resolve(ProjectionOrigin origin,bool key = false,bool validateFormatter = true)
    {
        var rule = new PresentationOverride(UseDefaultLabel:UseDefaults,UseDefaultFormatter:UseDefaults);
        var type = key && origin.Node.Segment is PathSegment.Key segment
            ? segment.KeyType : origin.Node switch
        {
            StructureNode.Scalar scalar => scalar.DeclaredType,
            StructureNode.Group group => group.DeclaredType,
            _ => null
        };
        if (type is not null && Types.TryGetValue(type,out var typed)) rule=typed.Apply(rule);
        if (origin.Node.Segment is PathSegment.Member { DeclaringType: { } owner } member &&
            Members.TryGetValue((owner,member.OriginalName),out var declared)) rule=(key ? declared.ForKey() : declared).Apply(rule);
        // The immediately enclosing collection declaration is encoded in the
        // original path, independent of flattening, filtering and synthetic rows.
        if (origin.Node.Segment is PathSegment.Key or PathSegment.Index &&
            origin.Path.Parent?.LastSegment is PathSegment.Member { DeclaringType: { } collectionOwner } collection)
        {
            var scoped = key ? Keys : Elements;
            if (scoped is not null && scoped.TryGetValue((collectionOwner,collection.OriginalName),out var item))
                rule=item.Apply(rule);
        }
        if (!Paths.IsEmpty && Paths.TryGetValue(origin.Path,out var exact)) rule=(key ? exact.ForKey() : exact).Apply(rule);
        if (validateFormatter) rule.ValidateFormatter(type);
        return rule;
    }
}
