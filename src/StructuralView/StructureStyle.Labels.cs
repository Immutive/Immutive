using System.Globalization;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

/// <summary>表示の見出しと状態の文言です。未指定の項目は UI カルチャに応じて日本語または英語になります。</summary>
public sealed record StructureLabels
{
    /// <summary>項目名の列です。</summary>
    public string? Item { get; init; }
    /// <summary>グループ表で要素のキーや位置を表す列です。</summary>
    public string? Key { get; init; }
    /// <summary>最上位を表す名前です。</summary>
    public string? Root { get; init; }
    /// <summary>指定した経路を隠した欄です。</summary>
    public string? Hidden { get; init; }
    /// <summary>横持ちの表で表示対象の値がない欄です。</summary>
    public string? NotProjected { get; init; }
    /// <summary>同じ欄で変更前と変更後を区切る文字列です。</summary>
    public string? InlineSeparator { get; init; }
    /// <summary>追加や削除などで子の表示を省いた場合の注記です。</summary>
    public string? Collapsed { get; init; }
    /// <summary>単一の入力を表示する値の列です。</summary>
    public string? Value { get; init; }
    /// <summary>変更前の列です。</summary>
    public string? Before { get; init; }
    /// <summary>変更後の列です。</summary>
    public string? After { get; init; }
    /// <summary>判定の列です。</summary>
    public string? Change { get; init; }
    /// <summary>追加の判定です。</summary>
    public string? Added { get; init; }
    /// <summary>削除の判定です。</summary>
    public string? Removed { get; init; }
    /// <summary>変更の判定です。</summary>
    public string? Modified { get; init; }
    /// <summary>並べ替えの判定です。</summary>
    public string? Reordered { get; init; }
    /// <summary>変更のない行の判定です。</summary>
    public string? Unchanged { get; init; }
    /// <summary>変更前後の値が同じ表示になったときの注記です。</summary>
    public string? DisplayCollision { get; init; }
    /// <summary>子を持つグループです。</summary>
    public string? Group { get; init; }
    /// <summary>空のグループです。</summary>
    public string? EmptyGroup { get; init; }
    /// <summary>取得した null です。</summary>
    public string? Null { get; init; }
    /// <summary>取得した空文字列です。</summary>
    public string? EmptyString { get; init; }
    /// <summary>一方の入力に対応する行がないときの表示です。</summary>
    public string? Missing { get; init; }
    /// <summary>変更がない場合のメッセージです。</summary>
    public string? NoChanges { get; init; }
    /// <summary>表示できる行がない場合のメッセージです。</summary>
    public string? NoVisibleRows { get; init; }
    /// <summary>非表示の変更件数を引数 {0} とする書式です。</summary>
    public string? HiddenChangesFormat { get; init; }

    internal E.RenderLabelSet Resolve(CultureInfo culture)
    {
        var defaults = E.RenderLabelSet.FromCulture(culture);
        return defaults with
        {
            Item = Item ?? defaults.Item,
            Key = Key ?? defaults.Key,
            Root = Root ?? defaults.Root,
            Hidden = Hidden ?? defaults.Hidden,
            NotProjected = NotProjected ?? defaults.NotProjected,
            InlineSeparator = InlineSeparator ?? defaults.InlineSeparator,
            Collapsed = Collapsed ?? defaults.Collapsed,
            Value = Value ?? defaults.Value,
            Before = Before ?? defaults.Before,
            After = After ?? defaults.After,
            Change = Change ?? defaults.Change,
            Added = Added ?? defaults.Added,
            Removed = Removed ?? defaults.Removed,
            Modified = Modified ?? defaults.Modified,
            Reordered = Reordered ?? defaults.Reordered,
            Unchanged = Unchanged ?? defaults.Unchanged,
            DisplayCollision = DisplayCollision ?? defaults.DisplayCollision,
            Group = Group ?? defaults.Group,
            EmptyGroup = EmptyGroup ?? defaults.EmptyGroup,
            Null = Null ?? defaults.Null,
            EmptyString = EmptyString ?? defaults.EmptyString,
            Missing = Missing ?? defaults.Missing,
            NoChanges = NoChanges ?? defaults.NoChanges,
            NoVisibleRows = NoVisibleRows ?? defaults.NoVisibleRows,
            HiddenChangesFormat = HiddenChangesFormat ?? defaults.HiddenChangesFormat
        };
    }
}
