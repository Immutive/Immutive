using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using E = StructuralView.Engine;

namespace StructuralView;

/// <summary>取得したノードの種類です。</summary>
public enum StructureNodeKind
{
    /// <summary>一つの値。</summary>
    Scalar,
    /// <summary>オブジェクトまたは繰り返し。</summary>
    Group
}

/// <summary>選択した項目への到達状態です。</summary>
public enum StructureValueStatus
{
    /// <summary>項目に到達しました。値自体がnullの場合を含みます。</summary>
    Present,
    /// <summary>指定された行がありません。</summary>
    Missing,
    /// <summary>途中の親オブジェクトまたは繰り返しがnullです。</summary>
    NullAncestor
}

/// <summary>必要なときに子を取得する読み取り専用ノードです。</summary>
public sealed class StructureNode
{
    internal E.StructureNode Inner { get; }
    private readonly Lazy<StructurePath> path;
    internal StructureNode(E.StructureNode inner, E.StructurePath path)
        : this(inner, () => path) { }

    internal StructureNode(E.StructureNode inner, Func<E.StructurePath> locate)
    {
        Inner = inner;
        path = new(() => new(locate()));
        Children = inner is E.StructureNode.Group group ? new ChildList(group, () => Path.Inner) : Array.Empty<StructureNode>();
    }
    /// <summary>ノードの種類です。</summary>
    public StructureNodeKind Kind => Inner is E.StructureNode.Scalar ? StructureNodeKind.Scalar : StructureNodeKind.Group;
    /// <summary>値またはグループの宣言型です。</summary>
    public Type? ValueType => Inner switch
    {
        E.StructureNode.Scalar scalar => scalar.DeclaredType,
        E.StructureNode.Group group => group.DeclaredType,
        _ => null
    };
    /// <summary>単一値です。グループに対する呼び出しは拒否します。</summary>
    public object? Value => Inner is E.StructureNode.Scalar scalar ? scalar.Value
        : throw new InvalidOperationException("A group has no scalar value.");
    /// <summary>比較用の位置です。表示順序や翻訳から独立しています。</summary>
    public StructurePath Path => path.Value;
    /// <summary>必要な子だけを評価する読み取り専用リストです。</summary>
    public IReadOnlyList<StructureNode> Children { get; }
    /// <summary>指定した言語の既定表示名を取得します。</summary>
    public string GetDisplayName(CultureInfo uiCulture)
    {
        ArgumentNullException.ThrowIfNull(uiCulture);
        return E.ProjectionPresentation.GetDisplayName(Inner.Segment, new(CultureInfo.CurrentCulture, uiCulture));
    }

    private sealed class ChildList(E.StructureNode.Group group, Func<E.StructurePath> path) : IReadOnlyList<StructureNode>
    {
        private readonly ConcurrentDictionary<int, Lazy<StructureNode>> cache = new();
        public int Count => group.Children.Count;
        public StructureNode this[int index]
        {
            get
            {
                ArgumentOutOfRangeException.ThrowIfNegative(index);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
                return cache.GetOrAdd(index, i => new(() =>
                {
                    var child = group.Children[i];
                    return new(child, () => path().Append(child.Segment));
                })).Value;
            }
        }
        public IEnumerator<StructureNode> GetEnumerator()
        {
            for (var i = 0; i < Count; i++) yield return this[i];
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>項目の取得結果です。欠損と、取得できたnullを区別します。</summary>
public sealed class StructureValue
{
    private readonly E.StructurePath location;
    private readonly E.StructureNode.Scalar? scalar;
    private StructurePath? path;
    private StructureNode? node;
    internal StructureValue(StructureValueStatus status, E.StructurePath path, E.StructureNode.Scalar? scalar)
        => (Status, location, this.scalar) = (status, path, scalar);
    /// <summary>到達状態です。</summary>
    public StructureValueStatus Status { get; }
    /// <summary>到達した位置です。行が欠損した場合は親までの位置です。</summary>
    public StructurePath Path => LazyInitializer.EnsureInitialized(ref path, () => new(location));
    /// <summary>取得成功時のノードです。</summary>
    public StructureNode? Node => scalar is null ? null : LazyInitializer.EnsureInitialized(ref node, () => new(scalar, location));
    /// <summary>取得成功時の値です。成功判定にはStatusを使います。</summary>
    public object? Value => scalar?.Value;
    /// <summary>取得成功時の値の宣言型です。</summary>
    public Type? ValueType => scalar?.DeclaredType;
}

/// <summary>一つの入力の評価単位です。ツリー・値一覧・出力で評価済みの値を共有します。</summary>
public sealed class StructureResult
{
    private readonly Lazy<E.StructureNode> root;
    private StructureNode? publicRoot;
    private readonly IEnumerable<StructureValue>? selectedValues;
    private readonly E.PresentationConfiguration? presentation;

    internal StructureResult(Func<E.StructureNode> evaluate, IEnumerable<E.FieldValue>? values = null,
        E.PresentationConfiguration? presentation = null)
    {
        this.presentation = presentation;
        root = new(evaluate);
        selectedValues = values?.Select(value => value switch
        {
            E.FieldValue.Present present => new StructureValue(StructureValueStatus.Present, present.Path, present.Scalar),
            E.FieldValue.Missing missing => new StructureValue(StructureValueStatus.Missing, missing.Path, null),
            E.FieldValue.NullAncestor missing => new StructureValue(StructureValueStatus.NullAncestor, missing.Path, null),
            _ => throw new InvalidOperationException("Unknown value state.")
        });
    }
    private StructureNode CreateRoot() => new(root.Value, E.StructurePath.Root);

    /// <summary>取得したツリーのルートです。</summary>
    public StructureNode Root => Volatile.Read(ref publicRoot)
        ?? LazyInitializer.EnsureInitialized(ref publicRoot, CreateRoot);
    /// <summary>選択順の値と欠損状態です。全体取得・比較の片側ではツリー内の単一値を列挙します。</summary>
    public IEnumerable<StructureValue> Values => selectedValues ?? E.StructureNodeExtensions.EnumerateScalars(root.Value)
        .Select(entry => new StructureValue(StructureValueStatus.Present, entry.Path, entry.Scalar));
    /// <summary>取得済みの値をMarkdownで表示します。</summary>
    public string RenderMarkdown(StructureStyle? style = null)
    {
        style ??= new();
        var projected = E.ProjectionTransform.Project(root.Value, style.Projection());
        return projected is null ? "" : E.MarkdownRendering.RenderMarkdown(projected, style.Context(), style.Configuration(presentation));
    }
    /// <summary>取得済みの値をエスケープ済みのHTML断片で表示します。</summary>
    public string RenderHtml(StructureStyle? style = null)
    {
        style ??= new();
        var projected = E.ProjectionTransform.Project(root.Value, style.Projection());
        return projected is null ? "" : E.HtmlRendering.RenderHtml(projected, style.Context(), style.Configuration(presentation));
    }
}

/// <summary>構造上の変更の種類です。</summary>
public enum StructureChangeKind
{
    /// <summary>項目または行の追加。</summary>
    Added,
    /// <summary>項目または行の削除。</summary>
    Removed,
    /// <summary>対応する値、構造境界または比較規則の変更。</summary>
    Modified,
    /// <summary>残存するキーの相対順序の変更。</summary>
    Reordered
}

/// <summary>一つの変更です。表示設定は変更分類に影響しません。</summary>
public sealed class StructureChange
{
    internal StructureChange(E.Change change, E.Comparison owner)
    {
        Path = new(change.Path);
        Kind = change switch
        {
            E.Change.Added => StructureChangeKind.Added,
            E.Change.Removed => StructureChangeKind.Removed,
            E.Change.Modified => StructureChangeKind.Modified,
            E.Change.Reordered => StructureChangeKind.Reordered,
            _ => throw new InvalidOperationException("Unknown change kind.")
        };
        var before = change switch { E.Change.Removed c => c.Before, E.Change.Modified c => c.Before, _ => null };
        var after = change switch { E.Change.Added c => c.After, E.Change.Modified c => c.After, _ => null };
        Before = before is null ? null : new(before, () => ActualPath(owner.Before, change.Path));
        After = after is null ? null : new(after, () => ActualPath(owner.After, change.Path));
        BeforeOrder = change is E.Change.Reordered order ? Array.AsReadOnly(order.BeforeOrder.Select(k => k.Value).ToArray()) : Array.Empty<object?>();
        AfterOrder = change is E.Change.Reordered reordered ? Array.AsReadOnly(reordered.AfterOrder.Select(k => k.Value).ToArray()) : Array.Empty<object?>();
    }

    // Locate only an explicitly requested event side. Reuse the original
    // indexes and cached nodes, retaining each side's actual key spelling.
    private static E.StructurePath ActualPath(E.StructureNode root, E.StructurePath logical)
    {
        var current = root;
        var actual = E.StructurePath.Root;
        foreach (var segment in logical)
        {
            if (current is not E.StructureNode.Group group)
                throw new InvalidOperationException("A change path left its source tree.");
            var index = -1;
            if (segment is E.PathSegment.Index position && group.Kind == E.GroupKind.Sequence)
                index = group.FindPosition(position.Position);
            else if (segment is E.PathSegment.Key key &&
                group.Kind is E.GroupKind.KeyedSequence or E.GroupKind.Map or E.GroupKind.Set)
            {
                if (!group.TryFindKey(key, out index)) index = -1;
            }
            else if (segment is E.PathSegment.Member member && group.Kind == E.GroupKind.Object)
                index = group.FindMember(member.Id);
            if (index < 0) throw new InvalidOperationException("A change path is absent from its source tree.");
            current = group.Children[index];
            actual = actual.Append(current.Segment);
        }
        return actual;
    }
    /// <summary>変更の種類です。</summary>
    public StructureChangeKind Kind { get; }
    /// <summary>照合に用いた論理位置です。</summary>
    public StructurePath Path { get; }
    /// <summary>変更前のノードです。追加・並べ替えではnullです。</summary>
    public StructureNode? Before { get; }
    /// <summary>変更後のノードです。削除・並べ替えではnullです。</summary>
    public StructureNode? After { get; }
    /// <summary>並べ替え前の残存キー順序です。それ以外は空です。</summary>
    public IReadOnlyList<object?> BeforeOrder { get; }
    /// <summary>並べ替え後の残存キー順序です。それ以外は空です。</summary>
    public IReadOnlyList<object?> AfterOrder { get; }
}

/// <summary>左右の評価結果と遅延取得する差分です。同じインスタンスから表示・集計を行います。</summary>
public sealed class StructureComparison
{
    private readonly E.Comparison inner;
    private StructureResult? before;
    private StructureResult? after;
    private ChangeCache? changes;
    private readonly E.PresentationConfiguration? presentation;
    internal StructureComparison(E.Comparison comparison, E.PresentationConfiguration? presentation = null)
    {
        inner = comparison;
        this.presentation = presentation;
    }
    private StructureResult CreateBefore()
    {
        var comparison = inner;
        return new(() => comparison.Before, presentation: presentation);
    }
    private StructureResult CreateAfter()
    {
        var comparison = inner;
        return new(() => comparison.After, presentation: presentation);
    }
    private ChangeCache CreateChanges() => new(inner);

    // Allocate the public change cache only for callers that enumerate changes.
    // Keep its callback once instead of creating a delegate for every element.
    private sealed class ChangeCache
    {
        private readonly ConditionalWeakTable<E.Change, StructureChange> cache = new();
        private readonly ConditionalWeakTable<E.Change, StructureChange>.CreateValueCallback create;
        internal ChangeCache(E.Comparison owner) => create = change => new(change, owner);
        internal StructureChange Get(E.Change change) => cache.GetValue(change, create);
    }
    /// <summary>変更前の結果です。</summary>
    public StructureResult Before => Volatile.Read(ref before) ?? LazyInitializer.EnsureInitialized(ref before, CreateBefore);
    /// <summary>変更後の結果です。</summary>
    public StructureResult After => Volatile.Read(ref after) ?? LazyInitializer.EnsureInitialized(ref after, CreateAfter);
    /// <summary>最初の差分までを調べます。</summary>
    public bool HasChanges => inner.HasChanges;
    /// <summary>差分を遅延列挙し、取得済みの変更を再利用します。</summary>
    public IEnumerable<StructureChange> Changes => inner.Changes.Select(
        (Volatile.Read(ref changes) ?? LazyInitializer.EnsureInitialized(ref changes, CreateChanges)).Get);
    /// <summary>元の差分を維持してMarkdownで表示します。</summary>
    public string RenderMarkdown(StructureStyle? style = null)
    {
        style ??= new();
        var projected = E.ProjectionTransform.Project(inner, style.Projection(), style.DifferencesOnly);
        return E.MarkdownRendering.RenderMarkdown(projected, style.Context(), style.Configuration(presentation));
    }
    /// <summary>元の差分を維持してHTML断片で表示します。</summary>
    public string RenderHtml(StructureStyle? style = null)
    {
        style ??= new();
        var projected = E.ProjectionTransform.Project(inner, style.Projection(), style.DifferencesOnly);
        return E.HtmlRendering.RenderHtml(projected, style.Context(), style.Configuration(presentation));
    }
}

public sealed partial class StructureView<T>
{
    /// <summary>一つの入力を取得します。同じ結果のツリー・値・出力は評価を共有します。</summary>
    /// <remarks>結果を使い終えるまで入力を変更せず、Getterは副作用のない関数にしてください。</remarks>
    public StructureResult Read(T input)
    {
        var presentation = Presentation;
        if (PreparedSelection is not { } selected) return new(() => InspectCore(input), presentation: presentation);
        var evaluation = selected.Evaluate(input);
        return new(evaluation.Root, evaluation.Values, presentation);
    }
    /// <summary>同じ定義と選択で二つの入力を比較します。</summary>
    /// <remarks>条件で選択した行は、左右の一方でも条件に一致すれば両側を比較します。</remarks>
    public StructureComparison Compare(T before, T after)
        => new(CompareCore(before, after), Presentation);
}
