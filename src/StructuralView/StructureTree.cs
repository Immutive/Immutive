using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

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
    /// <summary>指定された要素がありません。</summary>
    Missing,
    /// <summary>途中の親オブジェクトまたは繰り返しがnullです。</summary>
    NullAncestor
}

/// <summary>必要なときに子を取得する読み取り専用ノードです。</summary>
public sealed class StructureNode
{
    internal E.StructureNode Inner { get; }
    private readonly Lazy<StructurePath>? deferred;
    private readonly StructurePath? path;
    internal StructureNode(E.StructureNode inner, E.StructurePath path)
        : this(inner, new StructurePath(path)) { }

    internal StructureNode(E.StructureNode inner, Func<E.StructurePath> locate)
        : this(inner, new Lazy<StructurePath>(() => new(locate()))) { }

    internal StructureNode(E.StructureNode inner, Lazy<StructurePath> path) : this(inner) => deferred = path;
    internal StructureNode(E.StructureNode inner, StructurePath path) : this(inner) => this.path = path;

    private StructureNode(E.StructureNode inner)
    {
        Inner = inner;
        Children = inner is E.StructureNode.Group group ? new ChildList(group, () => Path.Inner) : Array.Empty<StructureNode>();
    }
    /// <summary>ノードの種類です。</summary>
    public StructureNodeKind Kind => Inner is E.StructureNode.Scalar ? StructureNodeKind.Scalar : StructureNodeKind.Group;
    /// <summary>グループが子を照合する方法です。単一値では null です。</summary>
    public StructureGroupKind? GroupKind => Inner is E.StructureNode.Group group ? (StructureGroupKind)group.Kind : null;
    /// <summary>子の照合に使うキーの宣言型です。キーを持たない場合は null です。</summary>
    public Type? KeyType => (Inner as E.StructureNode.Group)?.KeyType;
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
    public StructurePath Path => path ?? deferred!.Value;
    /// <summary>必要な子だけを評価する読み取り専用リストです。</summary>
    public IReadOnlyList<StructureNode> Children { get; }
    /// <summary>指定した言語の既定表示名を取得します。</summary>
    public string GetDisplayName(CultureInfo uiCulture)
    {
        ArgumentNullException.ThrowIfNull(uiCulture);
        return E.ProjectionPresentation.GetDisplayName(Inner.Segment, new(CultureInfo.CurrentCulture, uiCulture));
    }

    /// <summary>このノードを起点とした相対位置から子孫を探します。空の位置はこのノードを指します。</summary>
    /// <remarks>見つかったノードの Path は元のツリーのルートからの位置です。</remarks>
    public bool TryGetNode(StructurePath relativePath, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out StructureNode? node)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        var current = this;
        var segments = new E.StructurePath.RootFirstSegments(relativePath.Inner);
        for (int i = 0; i < relativePath.Count; i++)
        {
            int index = current.Inner is E.StructureNode.Group group ? group.FindChild(segments[i]) : -1;
            if (index < 0)
            {
                node = null;
                return false;
            }
            current = current.Children[index];
        }
        node = current;
        return true;
    }

    /// <summary>このノードと子孫を親から子へ深さ優先で列挙します。各ノードの Path は元の位置です。</summary>
    public IEnumerable<StructureNode> EnumerateNodes()
    {
        yield return this;
        if (Children.Count == 0) yield break;

        // 後続の兄弟がある階層だけを保存し、列挙を止めた先の子は取得しない。
        var pending = new Stack<(StructureNode Parent, int Next)>();
        var parent = this;
        int next = 0;
        while (true)
        {
            var child = parent.Children[next++];
            yield return child;
            if (child.Children.Count != 0)
            {
                if (next < parent.Children.Count) pending.Push((parent, next));
                parent = child;
                next = 0;
            }
            else if (next == parent.Children.Count)
            {
                if (!pending.TryPop(out var frame)) yield break;
                (parent, next) = frame;
            }
        }
    }

    /// <summary>このノードと子孫のうち、単一値を持つノードだけを深さ優先で列挙します。</summary>
    public IEnumerable<StructureNode> EnumerateScalars()
        => EnumerateNodes().Where(static node => node.Kind == StructureNodeKind.Scalar);

    private sealed class ChildList(E.StructureNode.Group group, Func<E.StructurePath> path) : IReadOnlyList<StructureNode>
    {
        // 値と失敗の共有は内部の子ノードが担う。ここでも Lazy で包むと、取得関数が
        // 再入を検知して処理を続けたときに、一時的な再入例外が他のスレッドに伝わる。
        private readonly ConcurrentDictionary<int, StructureNode> cache = new();
        public int Count => group.Children.Count;
        public StructureNode this[int index]
        {
            get
            {
                ArgumentOutOfRangeException.ThrowIfNegative(index);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
                return cache.GetOrAdd(index, static (i, owner) => owner.Wrap(i), this);
            }
        }
        private StructureNode Wrap(int index)
        {
            var child = group.Children[index];
            return new(child, () => path().Append(child.Segment));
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
    private readonly int selectionIndex;
    private StructurePath? path;
    private StructureNode? node;
    internal StructureValue(StructureValueStatus status, E.StructurePath path, E.StructureNode.Scalar? scalar, int selectionIndex = -1)
        => (Status, location, this.scalar, this.selectionIndex) = (status, path, scalar, selectionIndex);
    /// <summary>到達状態です。</summary>
    public StructureValueStatus Status { get; }
    /// <summary>辞書のキー項目を値として取得した場合に true を返します。</summary>
    public bool IsMapKey => scalar?.IsMapKey == true;
    /// <summary>この値に対応する指定の 0 始まりの位置です。選択せずに全体を取得した場合は null です。</summary>
    public int? SelectionIndex => selectionIndex < 0 ? null : selectionIndex;
    /// <summary>到達した位置です。指定された要素がない場合は、親の繰り返しまでの位置です。</summary>
    public StructurePath Path => LazyInitializer.EnsureInitialized(ref path, () => new(location));
    /// <summary>取得成功時のノードです。</summary>
    public StructureNode? Node => scalar is null ? null : LazyInitializer.EnsureInitialized(ref node, () => new(scalar, location));
    /// <summary>取得成功時の値です。成功判定にはStatusを使います。</summary>
    public object? Value => scalar?.Value;
    /// <summary>取得成功時の値の宣言型です。</summary>
    public Type? ValueType => scalar?.DeclaredType;
}

/// <summary>一つの入力から読み取る値のツリーです。ノードの探索、値の列挙、出力で取得済みの値を共有します。</summary>
public sealed partial class StructureTree
{
    private readonly Lazy<E.StructureNode> root;
    private StructureNode? publicRoot;
    private readonly IEnumerable<StructureValue>? selectedValues;
    private readonly E.PresentationConfiguration? presentation;
    internal object? ReadOrigin { get; init; }
    internal E.StructureNode Materialize() => root.Value;

    internal StructureTree(Lazy<E.StructureNode> root, IEnumerable<(int SelectionIndex, E.CatalogResult Result)>? values = null,
        E.PresentationConfiguration? presentation = null)
    {
        this.presentation = presentation;
        this.root = root;
        selectedValues = values?.Select(static entry =>
        {
            var result = entry.Result;
            var status = result.Status switch
            {
                E.CatalogStatus.Present when result.Node is E.StructureNode.Scalar => StructureValueStatus.Present,
                E.CatalogStatus.Missing => StructureValueStatus.Missing,
                E.CatalogStatus.NullAncestor => StructureValueStatus.NullAncestor,
                _ => throw new InvalidOperationException("Invalid field result.")
            };
            return new StructureValue(status, result.Path, (E.StructureNode.Scalar?)result.Node, entry.SelectionIndex);
        });
    }
    private StructureNode CreateRoot() => new(root.Value, E.StructurePath.Root);

    /// <summary>取得したツリーのルートです。</summary>
    public StructureNode Root => Volatile.Read(ref publicRoot)
        ?? LazyInitializer.EnsureInitialized(ref publicRoot, CreateRoot);

    /// <summary>論理位置からこのツリーのノードを探します。値が null でもノードがあれば true を返します。</summary>
    /// <remarks>選択外の位置には到達できません。欠損した値の Path は到達できた親を指す場合があります。</remarks>
    public bool TryGetNode(StructurePath path, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out StructureNode? node)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Root.TryGetNode(path, out node);
    }

    /// <summary>選択順の値と到達状態です。比較の片側では左右のどちらかで条件を満たした要素を対象にします。全体取得ではツリー内の単一値を列挙します。</summary>
    public IEnumerable<StructureValue> Values => selectedValues ?? E.StructureNodeExtensions.EnumerateScalars(root.Value)
        .Select(entry => new StructureValue(StructureValueStatus.Present, entry.Path, entry.Scalar));
    /// <summary>取得済みの値を Markdown として返します。改行は LF です。</summary>
    public string RenderMarkdown(StructureStyle? style = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        WriteMarkdown(writer, style);
        return writer.ToString();
    }

    /// <summary>取得済みの値を Markdown として書き込みます。出力先の改行設定を使い、閉じません。</summary>
    public void WriteMarkdown(TextWriter writer, StructureStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Write(new E.MarkdownReportWriter(writer), style);
    }

    /// <summary>取得済みの値を HTML 断片として返します。改行は LF です。</summary>
    public string RenderHtml(StructureStyle? style = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        WriteHtml(writer, style);
        return writer.ToString();
    }

    /// <summary>取得済みの値を HTML 断片として書き込みます。出力先の改行設定を使い、閉じません。</summary>
    public void WriteHtml(TextWriter writer, StructureStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Write(new E.HtmlReportWriter(writer), style);
    }

    /// <summary>取得済みの値を JSON の表示レポートとして返します。</summary>
    public string RenderJson(StructureStyle? style = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        WriteJson(writer, style);
        return writer.ToString();
    }

    /// <summary>取得済みの値を JSON の表示レポートとして書き込みます。出力先は閉じません。</summary>
    public void WriteJson(TextWriter writer, StructureStyle? style = null)
    {
        var report = new E.JsonReportWriter(writer);
        Write(report, style);
        report.Complete();
    }

    /// <summary>取得済みの値を XML の表示レポートとして返します。</summary>
    public string RenderXml(StructureStyle? style = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        WriteXml(writer, style);
        return writer.ToString();
    }

    /// <summary>取得済みの値を XML の表示レポートとして書き込みます。出力先は閉じません。</summary>
    public void WriteXml(TextWriter writer, StructureStyle? style = null)
    {
        using var report = new E.XmlReportWriter(writer);
        Write(report, style);
    }

    private void Write(E.ReportWriter writer, StructureStyle? style)
    {
        style ??= new();
        var projection = style.Projection();
        if (E.ProjectionTransform.Project(root.Value, projection) is { } projected)
            E.TableRenderer.Write(projected, writer, style.Context(), style.Configuration(presentation, columnRules: projection?.Rules));
    }
}

/// <summary>構造上の変更の種類です。</summary>
public enum StructureChangeKind
{
    /// <summary>項目または要素の追加。</summary>
    Added,
    /// <summary>項目または要素の削除。</summary>
    Removed,
    /// <summary>対応する値、構造境界または比較規則の変更。</summary>
    Modified,
    /// <summary>残存するキーの相対順序の変更。</summary>
    Reordered
}

/// <summary>グループの比較規則のうち、変更があった項目の組み合わせです。</summary>
[Flags]
public enum StructureCollectionPolicyChange
{
    /// <summary>規則の変更はありません。</summary>
    None = 0,
    /// <summary>グループの種類が変わりました。</summary>
    Domain = 1,
    /// <summary>キーや集合の要素を照合する規則が変わりました。</summary>
    KeyEquality = 2,
    /// <summary>コレクションの値の等価性を判定する規則が変わりました。</summary>
    ValueEquality = 4,
    /// <summary>順序を決める規則が変わりました。</summary>
    Ordering = 8
}

/// <summary>一つの変更です。表示設定は変更分類に影響しません。</summary>
public sealed class StructureChange
{
    internal E.Change Inner { get; }
    private E.StructureNode? beforeRoot;
    private StructurePath? path;
    private StructureNode? before;
    private StructureNode? after;

    internal static StructureChangeKind KindOf(E.Change change) => change switch
    {
        E.Change.Added => StructureChangeKind.Added,
        E.Change.Removed => StructureChangeKind.Removed,
        E.Change.Modified => StructureChangeKind.Modified,
        E.Change.Reordered => StructureChangeKind.Reordered,
        _ => throw new InvalidOperationException("Unknown change kind.")
    };

    internal StructureChange(E.Change change, E.Comparison owner)
    {
        Inner = change;
        Kind = KindOf(change);
        // 論理位置は削除時には変更前、それ以外は変更後の実際の位置。
        // 変更前のキー表記が異なり得る場合だけ、復元に必要なツリーを保持する。
        if (change is E.Change.Modified && HasKey(change.Path)) beforeRoot = owner.Before;
        BeforeOrder = change is E.Change.Reordered order ? Array.AsReadOnly(order.BeforeOrder.Select(k => k.Value).ToArray()) : Array.Empty<object?>();
        AfterOrder = change is E.Change.Reordered reordered ? Array.AsReadOnly(reordered.AfterOrder.Select(k => k.Value).ToArray()) : Array.Empty<object?>();
    }

    private static bool HasKey(E.StructurePath location)
    {
        for (var p = location; !p.IsRoot; p = p.Parent!)
            if (p.LastSegment is E.PathSegment.Key) return true;
        return false;
    }

    private static T Publish<T>(ref T? slot, T value) where T : class
        => Interlocked.CompareExchange(ref slot, value, null) ?? value;

    private StructureNode CreateBefore(E.StructureNode node)
    {
        var root = Volatile.Read(ref beforeRoot);
        var result = Publish(ref before, root is null
            ? new StructureNode(node, Path) : new StructureNode(node, Locate(root, Inner.Path)));
        // 公開したノードが位置を解決した後は、元のツリーを保持しない。
        if (root is not null) Volatile.Write(ref beforeRoot, null);
        return result;
    }

    private static Lazy<StructurePath> Locate(E.StructureNode root, E.StructurePath logical)
        => new(() => new(ActualPath(root, logical)));

    private static E.StructurePath ActualPath(E.StructureNode root, E.StructurePath logical)
        => E.StructureNodeExtensions.TryGetNode(root, logical, out _, resolvePath: true, out var actual)
            ? actual : throw new InvalidOperationException("A change path is absent from its source tree.");
    /// <summary>変更の種類です。</summary>
    public StructureChangeKind Kind { get; }
    /// <summary>順序のある一覧から削除された要素の、変更前の入力での 0 始まりの位置です。それ以外は null です。</summary>
    public int? BeforeIndex => (Inner as E.Change.Removed)?.BeforeIndex;
    /// <summary>順序のある一覧に追加された要素の、変更後の入力での 0 始まりの位置です。それ以外は null です。</summary>
    public int? AfterIndex => (Inner as E.Change.Added)?.AfterIndex;
    /// <summary>グループ全体の変更として検出した比較規則の違いです。値や要素の順序だけが変わった場合は None です。</summary>
    public StructureCollectionPolicyChange PolicyChanges => Inner is E.Change.Modified change
        ? (StructureCollectionPolicyChange)change.PolicyChanges : StructureCollectionPolicyChange.None;
    /// <summary>照合に用いた論理位置です。</summary>
    public StructurePath Path => Volatile.Read(ref path) ?? Publish(ref path, new StructurePath(Inner.Path));
    /// <summary>変更前のノードです。追加・並べ替えではnullです。</summary>
    public StructureNode? Before => Volatile.Read(ref before) ?? Inner switch
    {
        E.Change.Removed change => CreateBefore(change.Before),
        E.Change.Modified change => CreateBefore(change.Before),
        _ => null
    };
    /// <summary>変更後のノードです。削除・並べ替えではnullです。</summary>
    public StructureNode? After => Volatile.Read(ref after) ?? Inner switch
    {
        E.Change.Added change => CreateAfter(change.After),
        E.Change.Modified change => CreateAfter(change.After),
        _ => null
    };
    private StructureNode CreateAfter(E.StructureNode node)
        => Publish(ref after, new StructureNode(node, Path));
    /// <summary>並べ替え前の残存キー順序です。それ以外は空です。</summary>
    public IReadOnlyList<object?> BeforeOrder { get; }
    /// <summary>並べ替え後の残存キー順序です。それ以外は空です。</summary>
    public IReadOnlyList<object?> AfterOrder { get; }
}

/// <summary>左右の評価結果と遅延取得する差分です。同じインスタンスから表示・集計を行います。</summary>
public sealed partial class StructureComparison
{
    private readonly E.Comparison inner;
    private StructureTree? before;
    private StructureTree? after;
    private ChangeCache? changes;
    private readonly E.PresentationConfiguration? presentation;
    private readonly Func<bool, IEnumerable<(int SelectionIndex, E.CatalogResult Result)>>? selectedValues;
    internal StructureComparison(E.Comparison comparison, E.PresentationConfiguration? presentation = null,
        Func<bool, IEnumerable<(int SelectionIndex, E.CatalogResult Result)>>? selectedValues = null)
    {
        inner = comparison;
        this.presentation = presentation;
        this.selectedValues = selectedValues;
    }
    private StructureTree CreateBefore() => new(inner.BeforeRoot, selectedValues?.Invoke(true), presentation);
    private StructureTree CreateAfter() => new(inner.AfterRoot, selectedValues?.Invoke(false), presentation);
    private ChangeCache CreateChanges()
    {
        // 作成だけでは入力を読まないため、初回の競合時も公開した一つだけを共有できる。
        var candidate = new ChangeCache(inner);
        return Interlocked.CompareExchange(ref changes, candidate, null) ?? candidate;
    }

    private sealed class ChangeCache(E.Comparison owner) : IEnumerable<StructureChange>
    {
        private E.Comparison? pending = owner;
        private StructureChange? first;
        private List<StructureChange>? entries;
        internal bool? CompletedHasChanges => Volatile.Read(ref pending) is null ? first is not null : null;

        public IEnumerator<StructureChange> GetEnumerator()
        {
            if (Volatile.Read(ref pending) is { } source) return Enumerate(source);
            if (entries is not null) return entries.GetEnumerator();
            return first is null ? Enumerable.Empty<StructureChange>().GetEnumerator() : Single(first);
        }

        private static IEnumerator<StructureChange> Single(StructureChange entry)
        {
            yield return entry;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private IEnumerator<StructureChange> Enumerate(E.Comparison source)
        {
            // 比較順は固定。取得済みの範囲は並行列挙でも同じ変更を返す。
            // Getter の実行と呼び出し側への引き渡しはロックの外で行う。
            int index = 0;
            foreach (var change in source.StreamChanges())
            {
                StructureChange entry;
                // 最初の差分だけで止めた場合や差分が 1 件なら、一覧の領域は不要。
                // 内部の比較を同期に使い、リストは 2 件目で初めて作る。
                lock (source)
                {
                    if (index == 0) entry = first ??= new(change, source);
                    else
                    {
                        entries ??= new(4) { first! };
                        if (index == entries.Count) entries.Add(new(change, source));
                        entry = entries[index];
                    }
                }
                index++;
                yield return entry;
            }
            // 最後まで列挙できた場合だけ、以後の読み取りからロックを省く。
            Volatile.Write(ref pending, null);
        }
    }
    /// <summary>比較に使った変更前の値のツリーです。</summary>
    public StructureTree Before => Volatile.Read(ref before) ?? LazyInitializer.EnsureInitialized(ref before, CreateBefore);
    /// <summary>比較に使った変更後の値のツリーです。</summary>
    public StructureTree After => Volatile.Read(ref after) ?? LazyInitializer.EnsureInitialized(ref after, CreateAfter);
    /// <summary>最初の差分までを調べます。</summary>
    public bool HasChanges => Volatile.Read(ref changes)?.CompletedHasChanges ?? inner.HasChanges;
    /// <summary>差分を遅延列挙し、取得済みの変更を再利用します。</summary>
    public IEnumerable<StructureChange> Changes => Volatile.Read(ref changes)
        ?? CreateChanges();
    /// <summary>取得済みの比較結果を Markdown として返します。改行は LF です。</summary>
    public string RenderMarkdown(StructureStyle? style = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        WriteMarkdown(writer, style);
        return writer.ToString();
    }

    /// <summary>取得済みの比較結果を Markdown として書き込みます。出力先の改行設定を使い、閉じません。</summary>
    public void WriteMarkdown(TextWriter writer, StructureStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Write(new E.MarkdownReportWriter(writer), style);
    }

    /// <summary>取得済みの比較結果を HTML 断片として返します。改行は LF です。</summary>
    public string RenderHtml(StructureStyle? style = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        WriteHtml(writer, style);
        return writer.ToString();
    }

    /// <summary>取得済みの比較結果を HTML 断片として書き込みます。出力先の改行設定を使い、閉じません。</summary>
    public void WriteHtml(TextWriter writer, StructureStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Write(new E.HtmlReportWriter(writer), style);
    }

    /// <summary>取得済みの比較結果を JSON の表示レポートとして返します。</summary>
    public string RenderJson(StructureStyle? style = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        WriteJson(writer, style);
        return writer.ToString();
    }

    /// <summary>取得済みの比較結果を JSON の表示レポートとして書き込みます。出力先は閉じません。</summary>
    public void WriteJson(TextWriter writer, StructureStyle? style = null)
    {
        var report = new E.JsonReportWriter(writer);
        Write(report, style);
        report.Complete();
    }

    /// <summary>取得済みの比較結果を XML の表示レポートとして返します。</summary>
    public string RenderXml(StructureStyle? style = null)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        WriteXml(writer, style);
        return writer.ToString();
    }

    /// <summary>取得済みの比較結果を XML の表示レポートとして書き込みます。出力先は閉じません。</summary>
    public void WriteXml(TextWriter writer, StructureStyle? style = null)
    {
        using var report = new E.XmlReportWriter(writer);
        Write(report, style);
    }

    private void Write(E.ReportWriter writer, StructureStyle? style)
    {
        style ??= new();
        var projection = style.Projection();
        var projected = E.ProjectionTransform.Project(inner, projection, style.DifferencesOnly);
        E.TableRenderer.Write(projected, writer, style.Context(), style.Configuration(presentation, comparison: true, columnRules: projection?.Rules));
    }
}

public sealed partial class StructureSchema<T>
{
    // スキーマ全体をツリーの寿命まで保持せずに、取得元のインスタンスだけを識別する。
    private object? readIdentity;
    private object ReadIdentity => LazyInitializer.EnsureInitialized(ref readIdentity, static () => new object());

    /// <summary>一つの入力から値のツリーを作ります。各項目は必要なときに読み取ります。</summary>
    /// <remarks>子やキーを含めて不変かつ非循環の入力を渡します。コピーは作りません。値の取得や比較には安定し、副作用のない関数を使います。</remarks>
    public StructureTree Read(T input)
    {
        var presentation = Presentation;
        if (PreparedSelection is not { } selected)
            return new(new(() => InspectCore(input)), presentation: presentation) { ReadOrigin = ReadIdentity };
        var evaluation = selected.Evaluate(input);
        return new(new(evaluation.Root), evaluation.Results, presentation) { ReadOrigin = evaluation };
    }

    /// <summary>このスキーマの Read で得た二つの結果を比較します。未取得の値は必要になったときに読みます。</summary>
    /// <remarks>要素の選択条件に左右の一方でも一致すれば、両側を比較します。取得済みの値と失敗を再利用します。</remarks>
    /// <exception cref="ArgumentException">別のスキーマインスタンスから取得したツリー、または比較結果の片側を渡しました。</exception>
    public StructureComparison CompareTrees(StructureTree before, StructureTree after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        if (PreparedSelection is { } selected)
        {
            E.CatalogPlan<T>.Session Resolve(StructureTree tree, string argument)
                => tree.ReadOrigin is E.PreparedFieldSelection<T>.Evaluation evaluation && ReferenceEquals(evaluation.Selection, selected)
                    ? evaluation.Input : throw new ArgumentException("Expected a tree read with this selection.", argument);

            var comparison = selected.CompareSessions(Resolve(before, nameof(before)), Resolve(after, nameof(after)));
            return new(comparison.Comparison, Presentation, comparison.Values);
        }
        if (!ReferenceEquals(before.ReadOrigin, ReadIdentity))
            throw new ArgumentException("Expected a tree read with this schema.", nameof(before));
        if (!ReferenceEquals(after.ReadOrigin, ReadIdentity))
            throw new ArgumentException("Expected a tree read with this schema.", nameof(after));
        return new(new E.Comparison(before.Materialize, after.Materialize, ReferenceEquals(before, after)), Presentation);
    }

    /// <summary>同じ定義と選択で二つの入力を比較します。</summary>
    /// <remarks>不変かつ非循環の入力を二つ渡します。同一参照の比較は省くことがあります。要素の選択条件に左右の一方でも一致すれば、両側を比較します。</remarks>
    public StructureComparison Compare(T before, T after)
    {
        if (PreparedSelection is not { } selected) return new(CompareCore(before, after), Presentation);
        var evaluation = selected.EvaluateComparison(before, after);
        return new(evaluation.Comparison, Presentation, evaluation.Values);
    }
}
