using System.Collections.Immutable;
using System.Globalization;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

/// <summary>書式を適用する側です。単一の入力には Both だけを使います。</summary>
public enum StructureSide
{
    /// <summary>共通の書式。</summary>
    Both,
    /// <summary>比較の変更前だけ。</summary>
    Before,
    /// <summary>比較の変更後だけ。</summary>
    After
}

/// <summary>一つのメンバーまたは元の経路に適用する表示設定です。</summary>
public sealed record StructureItemStyle
{
    /// <summary>UI カルチャに応じた項目名です。null を返すと既定名を使います。</summary>
    public Func<CultureInfo, string?>? Label { get; init; }
    /// <summary>同じ親の中で小さい値を先に表示します。同順位では元の順序を維持します。</summary>
    public int? Order { get; init; }
    /// <summary>項目と子孫を表示から除外します。元の値と変更は保持します。</summary>
    public bool? Hidden { get; init; }
    /// <summary>オブジェクト内の子グループを省き、その直下の項目を一段上に表示します。</summary>
    public bool? Flatten { get; init; }
    /// <summary>平坦化した親の名前を子に付ける場合の区切りです。null なら親の名前を省きます。</summary>
    public string? FlattenSeparator { get; init; }
    /// <summary>表示言語ごとの区切りです。null を返す場合は FlattenSeparator、未指定ならピリオドを使います。</summary>
    public Func<CultureInfo, string?>? FlattenSeparatorProvider { get; init; }

    /// <summary>表示順の既定値を取り消し、元の順序を使います。Order と同時には指定できません。</summary>
    public bool ClearOrder { get; init; }
    /// <summary>繰り返しの表示方法です。null なら既定の設定を引き継ぎます。</summary>
    public StructureCollectionDisplay? CollectionDisplay { get; init; }
    /// <summary>子要素の表示キーの取得元です。非表示の項目も参照できます。</summary>
    public StructureDisplayKey? DisplayKey { get; init; }
    /// <summary>スキーマや属性の表示名を使うかどうかです。null は上位設定を引き継ぎます。</summary>
    public bool? UseDefaultLabel { get; init; }
    /// <summary>スキーマや属性の値書式を使うかどうかです。</summary>
    public bool? UseDefaultFormat { get; init; }
    /// <summary>キーの既定書式を使うかどうかです。</summary>
    public bool? UseDefaultKeyFormat { get; init; }

    private static readonly E.PresentationOverride Empty = new();
    private E.PresentationOverride Presentation { get; init; } = Empty;

    /// <summary>値の書式を指定した新しい設定を返します。型は表示時に宣言型と照合します。</summary>
    public StructureItemStyle WithFormat<T>(Func<T, CultureInfo, string?> format, StructureSide side = StructureSide.Both)
        => this with { Presentation = Format(Presentation, format, side) };

    /// <summary>繰り返しまたはその要素のキーの表示書式を指定します。照合には元のキーを使います。</summary>
    public StructureItemStyle WithKeyFormat<TKey>(Func<TKey, CultureInfo, string?> format, StructureSide side = StructureSide.Both)
        => this with { Presentation = Format(Presentation, format, side, key: true) };

    internal static E.PresentationOverride Format<T>(E.PresentationOverride rule,
        Func<T, CultureInfo, string?> format, StructureSide side, bool key = false, bool translate = false)
    {
        ArgumentNullException.ThrowIfNull(format);
        string? Apply(object? value, CultureInfo culture) => format((T)value!, culture);
        E.PresentationOverride Set(E.PresentationOverride target) => key
            ? target with { KeyFormatter = Apply, KeyFormatterType = typeof(T) }
            : target with { Formatter = Apply, FormatterType = typeof(T), UseUICulture = translate };
        return side switch
        {
            StructureSide.Both => Set(rule),
            StructureSide.Before => rule with { Before = Set(rule.Before ?? new()) },
            StructureSide.After => rule with { After = Set(rule.After ?? new()) },
            _ => throw new ArgumentOutOfRangeException(nameof(side))
        };
    }

    internal void ValidateElement(Type element, Type? key)
    {
        Check(Presentation);
        Check(Presentation.Before);
        Check(Presentation.After);

        void Check(E.PresentationOverride? rule)
        {
            if (rule?.FormatterType is { } format && format != element)
                throw new ArgumentException($"The element formatter must accept {element}.");
            if (rule?.KeyFormatterType is { } keyFormat && keyFormat != key)
                throw new ArgumentException("The key formatter does not match the collection key type.");
        }
    }

    // 表示順だけの指定で書式の探索を増やさず、書式だけの指定では元の配置を再利用する。
    internal ImmutableDictionary<TKey, E.PresentationOverride> SetPresentation<TKey>(
        ImmutableDictionary<TKey, E.PresentationOverride> rules, TKey key) where TKey : notnull =>
        Label is null && UseDefaultLabel is null && UseDefaultFormat is null &&
        UseDefaultKeyFormat is null && ReferenceEquals(Presentation, Empty)
            ? rules.Remove(key) : rules.SetItem(key, Presentation with
            {
                Label = Label, UseDefaultLabel = UseDefaultLabel, UseDefaultFormatter = UseDefaultFormat,
                UseDefaultKeyFormatter = UseDefaultKeyFormat
            });

    internal ImmutableDictionary<TKey, E.ProjectionOverride> SetProjection<TKey>(
        ImmutableDictionary<TKey, E.ProjectionOverride> rules, TKey key) where TKey : notnull
    {
        if (Order is not null && ClearOrder)
            throw new ArgumentException("Order and ClearOrder cannot both be specified.");
        if (CollectionDisplay is { } shape && !Enum.IsDefined(shape))
            throw new ArgumentOutOfRangeException(nameof(CollectionDisplay));
        if (CollectionDisplay == StructureCollectionDisplay.Entries && DisplayKey is not null)
            throw new ArgumentException("Dictionary entries already display their keys.");
        var separator = FlattenSeparator ?? (FlattenSeparatorProvider is not null ? "." : null);
        return Hidden is null && Order is null && Flatten is null && separator is null &&
            CollectionDisplay is null && DisplayKey is null && !ClearOrder
            ? rules.Remove(key) : rules.SetItem(key, new(Ignore: Hidden, Order: Order, Flatten: Flatten,
                ComposeName: separator is not null ? true : Flatten == true ? false : null,
                Separator: separator, SeparatorProvider: FlattenSeparatorProvider, Shape: (E.ProjectionShape?)CollectionDisplay,
                DisplayKey: DisplayKey?.Rule, ClearOrder: ClearOrder));
    }
}

public sealed partial record StructureStyle
{
    private E.PresentationRules Presentation { get; init; } = E.PresentationRules.Empty;
    private E.ProjectionRules ProjectionRules { get; init; } = E.ProjectionRules.Empty;

    /// <summary>値とキーの宣言型に共通の書式を指定します。項目・経路の書式があればそちらを優先します。</summary>
    public StructureStyle WithTypeFormat<T>(Func<T, CultureInfo, string?> format, StructureSide side = StructureSide.Both)
        => SetType(format, side, translate: false);

    /// <summary>列挙値を UI カルチャに応じて翻訳します。null 許容の列挙型にも適用します。</summary>
    public StructureStyle WithEnumLabels<TEnum>(Func<TEnum, CultureInfo, string?> translate) where TEnum : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(translate);
        return SetType(translate, StructureSide.Both, translate: true)
            .SetType<TEnum?>((value, ui) => value.HasValue ? translate(value.Value, ui) : null,
                StructureSide.Both, translate: true);
    }

    private StructureStyle SetType<T>(Func<T, CultureInfo, string?> format, StructureSide side, bool translate)
    {
        var rules = Presentation.Types;
        var current = rules.GetValueOrDefault(typeof(T)) ?? new();
        var rule = StructureItemStyle.Format(current, format, side, translate: translate);
        return this with { Presentation = Presentation with { Types = rules.SetItem(typeof(T), rule) } };
    }

    /// <summary>指定した宣言型の表示規則をまとめて設定します。メンバーや経路で個別に上書きできます。</summary>
    public StructureStyle WithType<T>(StructureItemStyle item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return this with
        {
            Presentation = Presentation with { Types = item.SetPresentation(Presentation.Types, typeof(T)) },
            ProjectionRules = ProjectionRules with { Types = item.SetProjection(ProjectionRules.Types, typeof(T)) }
        };
    }

    /// <summary>ルート直下のグループを型付きで指定します。同じ型の同じメンバーに共通です。</summary>
    public StructureStyle WithMember<T, TGroup>(StructureGroup<T, TGroup> group, StructureItemStyle item)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (group.Placement.Prefix.Steps is not [string id])
            throw new ArgumentException("Expected a direct group.", nameof(group));
        return WithMember<T>(id, item);
    }

    /// <summary>ルート直下の繰り返しを型付きで指定します。同じ型の同じメンバーに共通です。</summary>
    public StructureStyle WithMember<T, TElement>(StructureRepeat<T, TElement> repeat, StructureItemStyle item)
    {
        ArgumentNullException.ThrowIfNull(repeat);
        if (repeat.Path.Steps is not [string id])
            throw new ArgumentException("Expected a direct repeat.", nameof(repeat));
        return WithMember<T>(id, item);
    }

    /// <summary>指定した繰り返しの直下にあるすべての要素に表示設定を適用します。</summary>
    /// <remarks>
    /// ルートからグループをたどった先も指定できます。別の繰り返しの内側は指定できません。
    /// 辞書では値に WithFormat、キーに WithKeyFormat を使います。個々の WithPath が優先します。
    /// </remarks>
    public StructureStyle WithElement<T, TElement>(StructureRepeat<T, TElement> repeat, StructureItemStyle item)
    {
        ArgumentNullException.ThrowIfNull(repeat);
        ArgumentNullException.ThrowIfNull(item);
        var path = E.StructurePath.Root;
        foreach (var step in repeat.Path.Steps)
        {
            if (step is null) throw new ArgumentException("Expected a repeat outside other repeats.", nameof(repeat));
            path = path.Append(new E.PathSegment.Member(step));
        }
        if (path.IsRoot) throw new ArgumentException("Expected a named collection.", nameof(repeat));
        item.ValidateElement(typeof(TElement), repeat.Validate(repeat.Context).Repetition!.KeyType);
        var target = new E.ElementPlacement(typeof(T), path);
        var display = item.SetPresentation(Presentation.ElementPaths ??
            ImmutableDictionary<E.ElementPlacement, E.PresentationOverride>.Empty, target);
        var placement = item.SetProjection(ProjectionRules.ElementPaths ??
            ImmutableDictionary<E.ElementPlacement, E.ProjectionOverride>.Empty, target);
        return this with
        {
            Presentation = Presentation with { ElementPaths = display.IsEmpty ? null : display },
            ProjectionRules = ProjectionRules with { ElementPaths = placement.IsEmpty ? null : placement }
        };
    }

    /// <summary>ルート直下の単一値を型付きで指定します。同じ型の同じメンバーに共通です。</summary>
    public StructureStyle WithMember<T, TValue>(StructureField<T, TValue> field, StructureItemStyle item)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Path.Steps is not [string id])
            throw new ArgumentException("Expected a direct member.", nameof(field));
        return WithMember<T>(id, item);
    }

    /// <summary>その階層の入力型とメンバー ID で、すべての出現位置の表示設定を指定します。</summary>
    /// <remarks>実行時定義ではその階層の入力型と登録した ID を使います。同じ指定先では後の設定で置き換えます。</remarks>
    public StructureStyle WithMember<TOwner>(string memberId, StructureItemStyle item)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        ArgumentNullException.ThrowIfNull(item);
        var key = (typeof(TOwner), memberId);
        return this with
        {
            Presentation = Presentation with { Members = item.SetPresentation(Presentation.Members, key) },
            ProjectionRules = ProjectionRules with { Members = item.SetProjection(ProjectionRules.Members, key) }
        };
    }

    /// <summary>元の経路だけに設定を適用します。指定した設定はメンバーの設定より優先します。</summary>
    /// <remarks>表示上の移動や平坦化の前の経路を指定します。同じ指定先では後の設定で置き換えます。</remarks>
    public StructureStyle WithPath(StructurePath path, StructureItemStyle item)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(item);
        return this with
        {
            Presentation = Presentation with { Paths = item.SetPresentation(Presentation.Paths, path.Inner) },
            ProjectionRules = ProjectionRules with { Paths = item.SetProjection(ProjectionRules.Paths, path.Inner) }
        };
    }
}
