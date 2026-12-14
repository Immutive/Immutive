using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Immutive.StructuralView.Engine;

/// <summary>左右比較行の表示順序を決める優先側。</summary>
internal enum ComparisonRowOrder
{
    /// <summary>変更後の投影順序を優先します（既定）。</summary>
    After = 0,
    /// <summary>変更前の投影順序を優先します。</summary>
    Before = 1
}

/// <summary>左右の投影行と各側の階層深度を保持する読み取り専用の比較行。</summary>
/// <remarks>元の欠損と投影上の行なしは異なります。元の左右情報は存在する行のSourceから参照できます。</remarks>
[System.Diagnostics.DebuggerDisplay("{DebuggerText,nq}")]
internal sealed class ComparisonRow
{
    private string DebuggerText => InspectionDebugView.Row(this);
    internal ComparisonRow(ProjectedNode? before, int? beforeDepth,
        ProjectedNode? after, int? afterDepth)
    {
        Before = before;
        BeforeDepth = beforeDepth;
        After = after;
        AfterDepth = afterDepth;
    }

    /// <summary>変更前の投影行。投影上存在しない場合はnull。</summary>
    public ProjectedNode? Before { get; }
    /// <summary>変更前の投影ルートからの深度。行がなければnull。</summary>
    public int? BeforeDepth { get; }
    /// <summary>変更後の投影行。投影上存在しない場合はnull。</summary>
    public ProjectedNode? After { get; }
    /// <summary>変更後の投影ルートからの深度。行がなければnull。</summary>
    public int? AfterDepth { get; }
}

/// <summary>投影済みの単一ツリーまたは比較結果を行として走査します。</summary>
internal static class ProjectionTraversal
{
    /// <summary>起点を深度0として、投影部分木を深さ優先先行順で遅延列挙します。</summary>
    /// <param name="node">投影の起点。</param>
    /// <returns>元の投影行と相対深度。書式化や比較を実行しません。</returns>
    public static IEnumerable<(ProjectedNode Node, int Depth)> EnumerateRows(this ProjectedNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return Walk(node);
    }

    /// <summary>優先側の順序を維持して左右の投影行を対応付けます。</summary>
    /// <param name="comparison">取得済みの比較投影。</param>
    /// <param name="order">順序を優先する側。既定は変更後。</param>
    /// <returns>左右の対応行。非優先側のみの行は次の対応行の直前、対応行がなければ末尾に配置します。</returns>
    /// <remarks>左右で対応する順序が異なる場合に照合用索引を構築します。行の参照同一性は再列挙間で保証しません。元の比較や書式化を実行しません。</remarks>
    public static IEnumerable<ComparisonRow> EnumerateRows(this ProjectedComparison comparison,
        ComparisonRowOrder order = ComparisonRowOrder.After)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        if (order is not (ComparisonRowOrder.After or ComparisonRowOrder.Before))
            throw new ArgumentOutOfRangeException(nameof(order));
        return Align(comparison, order == ComparisonRowOrder.After);
    }

    private static IEnumerable<(ProjectedNode Node, int Depth)> Walk(ProjectedNode? root)
    {
        if (root is null) yield break;
        yield return (root, 0);
        var stack = new Stack<(ImmutableArray<ProjectedNode> Children, int Index, int Depth)>();
        if (!root.ChildArray.IsEmpty) stack.Push((root.ChildArray, 0, 1));
        while (stack.TryPop(out var frame))
        {
            var child = frame.Children[frame.Index];
            if (frame.Index + 1 < frame.Children.Length)
                stack.Push((frame.Children, frame.Index + 1, frame.Depth));
            if (!child.ChildArray.IsEmpty)
                stack.Push((child.ChildArray, 0, frame.Depth + 1));
            yield return (child, frame.Depth);
        }
    }

    private static (ProjectionSource Source, ProjectionRole Role) Key(ProjectedNode node)
        => (node.Source, node.Role);

    private sealed class KeyComparer : IEqualityComparer<(ProjectionSource Source, ProjectionRole Role)>
    {
        internal static readonly KeyComparer Instance = new();
        public bool Equals((ProjectionSource Source, ProjectionRole Role) x,
            (ProjectionSource Source, ProjectionRole Role) y)
            => ReferenceEquals(x.Source, y.Source) && x.Role == y.Role;
        public int GetHashCode((ProjectionSource Source, ProjectionRole Role) key)
            => HashCode.Combine(RuntimeHelpers.GetHashCode(key.Source), key.Role);
    }

    private static ComparisonRow Pair(bool afterFirst, (ProjectedNode Node, int Depth)? primary,
        (ProjectedNode Node, int Depth)? secondary)
        => afterFirst
            ? new(secondary?.Node, secondary?.Depth, primary?.Node, primary?.Depth)
            : new(primary?.Node, primary?.Depth, secondary?.Node, secondary?.Depth);

    private static IEnumerable<ComparisonRow> Align(ProjectedComparison comparison, bool afterFirst)
    {
        var primary = afterFirst ? comparison.After : comparison.Before;
        var secondary = afterFirst ? comparison.Before : comparison.After;
        // Each (source, role) occurs at most once per side. A matching prefix
        // cannot anchor a later unmatched row, so stream it without an index.
        using var first = Walk(primary).GetEnumerator();
        using var second = Walk(secondary).GetEnumerator();
        int paired = 0;
        while (true)
        {
            bool hasFirst = first.MoveNext(), hasSecond = second.MoveNext();
            if (!hasFirst || !hasSecond)
            {
                for (; hasFirst; hasFirst = first.MoveNext())
                    yield return Pair(afterFirst, first.Current, null);
                for (; hasSecond; hasSecond = second.MoveNext())
                    yield return Pair(afterFirst, null, second.Current);
                yield break;
            }
            if (!KeyComparer.Instance.Equals(Key(first.Current.Node), Key(second.Current.Node))) break;
            yield return Pair(afterFirst, first.Current, second.Current);
            paired++;
        }

        var keys = new HashSet<(ProjectionSource Source, ProjectionRole Role)>(KeyComparer.Instance);
        do
        {
            if (!keys.Add(Key(first.Current.Node)))
                throw new InvalidOperationException("Duplicate projection row identity.");
        } while (first.MoveNext());

        // Each pending run is anchored to the next matched row in secondary order.
        var matches = new Dictionary<(ProjectionSource Source, ProjectionRole Role),
            ((ProjectedNode Node, int Depth) Row, List<(ProjectedNode Node, int Depth)>? Prefix)>(KeyComparer.Instance);
        List<(ProjectedNode Node, int Depth)>? pending = null;
        do
        {
            var row = second.Current;
            var key = Key(row.Node);
            if (!keys.Contains(key))
            {
                (pending ??= []).Add(row);
                continue;
            }
            matches.Add(key, (row, pending));
            pending = null;
        } while (second.MoveNext());

        foreach (var row in Walk(primary).Skip(paired))
        {
            if (matches.TryGetValue(Key(row.Node), out var match))
            {
                if (match.Prefix is { } prefix)
                    foreach (var extra in prefix) yield return Pair(afterFirst, null, extra);
                yield return Pair(afterFirst, row, match.Row);
            }
            else yield return Pair(afterFirst, row, null);
        }
        if (pending is { } tail)
            foreach (var extra in tail) yield return Pair(afterFirst, null, extra);
    }
}
