using System.Globalization;
using System.Text;

namespace Immutive.StructuralView.Engine;

// Display is evaluated against an existing projection. Formatting callbacks
// are invoked only by the requested display operation.
/// <summary>取得済み元データを表示文字列へ変換する操作。比較・投影を再実行しません。</summary>
internal static class ProjectionPresentation
{
    /// <summary>名前合成とローカライズを適用した表示名を取得します。</summary>
    /// <param name="row">投影行。</param>
    /// <param name="context">表示カルチャ。</param>
    /// <param name="options">表示設定。nullは既定。</param>
    public static string GetDisplayName(this ProjectedNode row,PresentationContext context,
        PresentationConfiguration? options=null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(context);
        return Name(row,context,options?.Rules);
    }

    /// <summary>Scalarまたは合成キーの表示値を取得します。対象外の行ではnullです。</summary>
    /// <param name="row">投影行。</param>
    /// <param name="context">表示カルチャ。</param>
    /// <param name="options">表示設定。nullは既定。</param>
    public static string? GetDisplayValue(this ProjectedNode row,PresentationContext context,
        PresentationConfiguration? options=null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(context);
        return Value(row,context,options?.Rules);
    }

    /// <summary>投影規則に従う表示キーを取得します。元の照合キーは変更しません。</summary>
    /// <param name="row">投影行。</param>
    /// <param name="context">表示カルチャ。</param>
    /// <param name="options">表示設定。nullは既定。</param>
    public static string? GetDisplayKey(this ProjectedNode row,PresentationContext context,
        PresentationConfiguration? options=null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(context);
        return DisplayKey(row,context,options?.Rules);
    }

    /// <summary>Scalar同士の直接変更の左右表示を取得します。対象外の行ではnullです。</summary>
    /// <param name="row">投影行。</param>
    /// <param name="context">表示カルチャ。</param>
    /// <param name="options">左右共通の表示設定。</param>
    public static ScalarChangeDisplay? GetChangeDisplay(this ProjectedNode row,PresentationContext context,
        PresentationConfiguration? options=null)
        =>row.GetChangeDisplay(context,options,options);

    /// <summary>Scalar同士の直接変更の左右表示を取得します。対象外の行ではnullです。</summary>
    /// <param name="row">投影行。</param>
    /// <param name="context">表示カルチャ。</param>
    /// <param name="beforeOptions">変更前の表示設定。</param>
    /// <param name="afterOptions">変更後の表示設定。</param>
    public static ScalarChangeDisplay? GetChangeDisplay(this ProjectedNode row,PresentationContext context,
        PresentationConfiguration? beforeOptions,PresentationConfiguration? afterOptions)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(context);
        return row.Role==ProjectionRole.Node
            ? ChangeDisplay(row.Source,context,beforeOptions?.Rules,afterOptions?.Rules)
            : null;
    }

    /// <summary>差分単体の元のScalar値を、宣言時の既定書式で表示します。</summary>
    /// <remarks>祖先の左右別の元Pathを必要とする設定には、ProjectedNodeの操作を使用してください。</remarks>
    public static ScalarChangeDisplay? GetChangeDisplay(this Change change,PresentationContext context)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(context);
        return ChangeDisplay(change,context);
    }

    /// <summary>元のセグメントの既定表示名を取得します。</summary>
    public static string GetDisplayName(this PathSegment segment,PresentationContext context)
    {
        ArgumentNullException.ThrowIfNull(segment);
        ArgumentNullException.ThrowIfNull(context);
        return Name(segment,context);
    }

    /// <summary>元のScalar値の既定書式による表示文字列を取得します。</summary>
    public static string GetDisplayValue(this StructureNode.Scalar scalar,PresentationContext context)
    {
        ArgumentNullException.ThrowIfNull(scalar);
        ArgumentNullException.ThrowIfNull(context);
        return Value(scalar,context);
    }

    internal static string Name(ProjectedNode row, PresentationContext context, PresentationRules? rules = null)
    {
        var parts = row.ExplicitName;
        if (parts.IsDefault)
            return rules is null ? Name(row.Origin.Node.Segment, context) : Name(row.Origin, context, rules);
        if (parts.IsEmpty) return string.Empty;
        if (parts.Length == 1)
        {
            var part = parts[0];
            return string.Concat(Separator(part), Label(part));
        }
        var text = new StringBuilder();
        foreach (var part in parts)
            text.Append(Separator(part)).Append(Label(part));
        return text.ToString();

        string Separator(ProjectionNamePart part) =>
            part.SeparatorProvider?.Invoke(context.UICulture) ?? part.Separator;
        string Label(ProjectionNamePart part) =>
            rules is null ? Name(part.Segment, context) : Name(part.Origin, context, rules);
    }

    private static string Name(ProjectionOrigin origin,PresentationContext context,PresentationRules rules)
    {
        var segment=origin.Node.Segment;
        var rule=rules.Resolve(origin,key:segment is PathSegment.Key,validateFormatter:false);
        var label=rule.Label?.Invoke(context.UICulture);
        if (label is not null) return label;
        return segment switch
        {
            PathSegment.Member member when rule.UseDefaultLabel == false =>
                rules.UseMemberIds ? member.Id : member.OriginalName,
            PathSegment.Member member => member.Label?.Invoke(context.UICulture) ?? member.OriginalName,
            PathSegment.Key k => Key(k, context, rule, rules.NumberFormat),
            _ => Name(segment,context)
        };
    }

    internal static string Name(PathSegment segment, PresentationContext context) => segment switch
    {
        PathSegment.Member m => m.Label?.Invoke(context.UICulture) ?? m.OriginalName,
        PathSegment.Key k => Key(k,context),
        PathSegment.Index i => i.Position.ToString(context.Culture),
        _ => ""
    };

    // The member lookup reads the immutable original group, including rows
    // removed by projection. Missing and present-null have different results.
    internal static string? DisplayKey(ProjectedNode row, PresentationContext context, PresentationRules? rules = null)
    {
        var rule = row.DisplayKey;
        return rule?.Kind switch
        {
            DisplayKeyKind.SourceIndex => row.Origin.Index?.ToString(context.Culture),
            DisplayKeyKind.ProjectedIndex => row.Index?.ToString(context.Culture),
            DisplayKeyKind.Member => row.Origin.Node is StructureNode.Group group
                ? group.Children.OfType<StructureNode.Scalar>().FirstOrDefault(n =>
                    n.Segment is PathSegment.Member member && member.Id == rule.MemberId) is { } memberValue
                    ? ValueAt(memberValue,new(memberValue,row.Origin.Path.Append(memberValue.Segment),null),context,rules) : null : null,
            _ => Name(row,context,rules)
        };
    }

    internal static string? Value(ProjectedNode row, PresentationContext context, PresentationRules? rules = null) =>
        row.Role switch
        {
            ProjectionRole.MapKey when row.Origin.Node.Segment is PathSegment.Key key =>
                Key(key, context, rules?.Resolve(row.Origin, key: true), rules?.NumberFormat),
            ProjectionRole.Node when row.Origin.Node is StructureNode.Scalar scalar =>
                ValueAt(scalar,row.Origin,context,rules),
            _ => null
        };

    internal static string ValueAt(StructureNode.Scalar scalar, ProjectionOrigin origin,
        PresentationContext context, PresentationRules? rules)
    {
        if (scalar.IsMapKey && scalar.Segment is PathSegment.Key key)
            return Key(key, context, rules?.Resolve(origin, key: true), rules?.NumberFormat);
        var rule = rules?.Resolve(origin);
        return Override(scalar.Value, context, rule) ??
            (rule?.UseDefaultFormatter == false ? null : rules?.FieldFormatter?.Invoke(origin, context)) ??
            Format(scalar.Value, scalar.DeclaredType, scalar.Formatter, scalar.StandardFormatter,
                context, rule, rules?.NumberFormat);
    }

    // Unlike Change.Path, a matched source preserves the actual path on each
    // side, including ancestors whose equivalent keys have different spellings.
    internal static ScalarChangeDisplay? ChangeDisplay(ProjectionSource source,PresentationContext context,
        PresentationRules? beforeRules,PresentationRules? afterRules) =>
        source.DirectChange is Change.Modified { Before: StructureNode.Scalar before, After: StructureNode.Scalar after }
            ? new(ValueAt(before,new(before,source.BeforePath!,source.BeforeIndex),context,beforeRules),
                ValueAt(after,new(after,source.AfterPath!,source.AfterIndex),context,afterRules))
            : null;

    internal static ScalarChangeDisplay? ChangeDisplay(Change change, PresentationContext context) =>
        change is Change.Modified { Before: StructureNode.Scalar before, After: StructureNode.Scalar after }
            ? new(Value(before,context),Value(after,context)) : null;

    internal static string Value(StructureNode.Scalar scalar, PresentationContext context) =>
        Format(scalar.Value, scalar.DeclaredType, scalar.Formatter, scalar.StandardFormatter, context);

    private static string Key(PathSegment.Key key, PresentationContext context,
        PresentationOverride? rule = null, string? numberFormat = null)
    {
        rule?.ValidateFormatter(key.KeyType);
        return Override(key.Value, context, rule) ??
            Format(key.Value, key.KeyType, key.Formatter, key.StandardFormatter, context, rule, numberFormat);
    }

    private static string? Override(object? value, PresentationContext context, PresentationOverride? rule) =>
        rule?.Formatter?.Invoke(value, rule.UseUICulture ? context.UICulture : context.Culture);

    private static string Format(object? value, Type type, Func<object?, CultureInfo, string?>? formatter,
        Func<object?, CultureInfo, string?>? standard, PresentationContext context,
        PresentationOverride? rule = null, string? numberFormat = null)
    {
        if (rule?.UseDefaultFormatter != false)
        {
            var text = formatter?.Invoke(value, context.Culture) ?? standard?.Invoke(value, context.UICulture);
            if (text is not null) return text;
        }
        if (numberFormat is not null && value is IFormattable number &&
            (CatalogNumericType.IsNumeric(type) ||
             CatalogVariantDescriptor.Standard(type) is { } report && CatalogNumericType.IsNumeric(report.BasicType)))
            return number.ToString(numberFormat, context.Culture);
        return DisplayFormatting.Format(value, context.Culture);
    }
}
