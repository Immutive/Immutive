namespace Immutive.StructuralView;

/// <summary>左右の表示順が異なるときに優先する側です。</summary>
public enum StructureComparisonOrder
{
    /// <summary>変更後の表示順を保ちます。</summary>
    After,
    /// <summary>変更前の表示順を保ちます。</summary>
    Before
}
