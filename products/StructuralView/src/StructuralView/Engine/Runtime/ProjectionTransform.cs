namespace Immutive.StructuralView.Engine;

/// <summary>元スナップショットと比較結果を再利用する投影操作。</summary>
internal static class ProjectionTransform
{
    /// <summary>元スナップショットを投影します。ルートを除外した場合はnullです。</summary>
    /// <param name="snapshot">取得済み元スナップショット。</param>
    /// <param name="options">投影設定。nullは既定設定。</param>
    public static ProjectedNode? Project(this StructureNode snapshot,ProjectionConfiguration? options=null)
        =>ProjectionEngine.Project(snapshot, options is null || ReferenceEquals(options,ProjectionConfiguration.Empty)
            ? null : options.Rules.Resolve);

    /// <summary>左右を同じ設定で投影します。元の比較は再実行しません。</summary>
    /// <param name="comparison">取得済み比較結果。</param>
    /// <param name="options">左右共通の投影設定。</param>
    /// <param name="changesOnly">trueなら差分に関連する部分を表示。falseなら全体。</param>
    public static ProjectedComparison Project(this Comparison comparison,ProjectionConfiguration? options=null,
        bool changesOnly=true)
        =>comparison.Project(options,options,changesOnly);

    /// <summary>左右を別の設定で投影します。元の比較は再実行しません。</summary>
    /// <param name="comparison">取得済み比較結果。</param>
    /// <param name="beforeOptions">変更前の投影設定。nullは既定。</param>
    /// <param name="afterOptions">変更後の投影設定。nullは既定。</param>
    /// <param name="changesOnly">trueなら差分に関連する部分を表示。falseなら全体。</param>
    public static ProjectedComparison Project(this Comparison comparison,ProjectionConfiguration? beforeOptions,
        ProjectionConfiguration? afterOptions,bool changesOnly=true)
        =>ProjectionEngine.Project(comparison,changesOnly,
            (beforeOptions??ProjectionConfiguration.Empty).Rules.Resolve,
            (afterOptions??ProjectionConfiguration.Empty).Rules.Resolve);
}
