using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

public sealed partial class StructureTree
{
    /// <summary>画面用のツリーを作り、表示対象の項目を表示順に書式化します。</summary>
    public StructureDisplayTree ForDisplay(StructureStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        var projection = style.Projection();
        var projected = E.ProjectionTransform.Project(root.Value, projection);
        var configuration = style.Configuration(presentation, columnRules: projection?.Rules);
        return new DisplayTreeBuilder(style.Context(), configuration).Build(projected, configuration.Presentation);
    }
}

public sealed partial class StructureComparison
{
    /// <summary>比較で照合した項目の対応を保ちながら、左右の表示ツリーを作ります。</summary>
    public StructureDisplayComparison ForDisplay(StructureStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return ForDisplay(style, style);
    }

    /// <summary>表示対象や順序、書式を左右別に指定します。差分に絞るかどうかは両側で揃えます。</summary>
    public StructureDisplayComparison ForDisplay(StructureStyle beforeStyle, StructureStyle afterStyle)
    {
        ArgumentNullException.ThrowIfNull(beforeStyle);
        ArgumentNullException.ThrowIfNull(afterStyle);
        if (beforeStyle.DifferencesOnly != afterStyle.DifferencesOnly)
            throw new ArgumentException("DifferencesOnly must agree across both styles.", nameof(afterStyle));

        bool shared = ReferenceEquals(beforeStyle, afterStyle);
        var left = beforeStyle.Projection();
        var right = shared ? left : afterStyle.Projection();
        var projected = E.ProjectionTransform.Project(inner, left, right, beforeStyle.DifferencesOnly);
        var before = new DisplayTreeBuilder(beforeStyle.Context(), beforeStyle.Configuration(presentation, comparison: true, columnRules: left?.Rules));
        var after = shared ? before :
            new DisplayTreeBuilder(afterStyle.Context(), afterStyle.Configuration(presentation, comparison: true, columnRules: right?.Rules));
        return new(projected, Changes, before, after);
    }
}

/// <summary>表示順と書式を適用した読み取り専用のツリーです。</summary>
public readonly partial struct StructureDisplayTree
{
    internal DisplayOutput? Output { get; }
    internal StructureDisplayTree(StructureDisplayNode? root, DisplayOutput output) => (Root, Output) = (root, output);

    /// <summary>表示上のルートです。ルート自体が非表示なら null です。</summary>
    public StructureDisplayNode? Root { get; }

    /// <summary>表示される単一値のノードを、画面の上から順に列挙します。</summary>
    public IEnumerable<StructureDisplayNode> Values => StructureDisplayNode.Walk(Root, valuesOnly: true);

    /// <summary>ルートを含む全項目を、親、子の順に深さ優先で列挙します。</summary>
    public IEnumerable<StructureDisplayNode> EnumerateNodes() => StructureDisplayNode.Walk(Root, valuesOnly: false);
}

/// <summary>表示項目が表す内容です。</summary>
public enum StructureDisplayRole
{
    /// <summary>元の項目です。辞書の値も含みます。</summary>
    Node,
    /// <summary>辞書のキーと値をまとめる表示用の親です。</summary>
    MapEntry,
    /// <summary>辞書から表示用に取り出したキーです。</summary>
    MapKey
}

/// <summary>画面に表示する項目です。文言はプレーンテキストです。</summary>
public sealed class StructureDisplayNode
{
    internal E.ProjectedNode Inner { get; }
    internal E.RenderCell Cell { get; }
    private StructurePath? path;

    internal StructureDisplayNode(E.ProjectedNode node, string name, string path, E.RenderCell cell,
        E.RenderLabelSet labels, int depth, DisplayTreeBuilder.Item? item, List<StructureDisplayNode>? children)
    {
        Inner = node;
        Cell = cell;
        Depth = depth;
        Name = name;
        DisplayPath = path;
        Kind = cell.Kind is E.RenderCellKind.Group or E.RenderCellKind.EmptyGroup
            ? StructureNodeKind.Group : StructureNodeKind.Scalar;
        IsNull = cell.Kind is E.RenderCellKind.Null;
        IsEmptyString = cell.Kind is E.RenderCellKind.EmptyString;
        Text = cell.Text ?? "";
        if (cell.Kind != E.RenderCellKind.Value)
        {
            var state = labels.StateLabel(cell.Kind);
            Text = Text.Length == 0 ? state : $"{Text} ({state})";
        }
        ChangeKind = node.DirectChange is null ? null : item?.RelatedChange?.Change.Kind;
        Status = item?.Status ?? "";
        RelatedChange = item?.RelatedChange;
        HasDisplayCollision = item?.HasDisplayCollision ?? false;
        Children = children is null ? Array.Empty<StructureDisplayNode>() : children.AsReadOnly();
    }

    /// <summary>ルートを 0 とする表示上の深さです。</summary>
    public int Depth { get; }
    /// <summary>元の配列やリストでの 0 始まりの位置です。位置を持たない場合は null です。</summary>
    public int? SourceIndex => Inner.Origin.Index;
    /// <summary>表示上の親の中での 0 始まりの位置です。ルートでは null です。</summary>
    public int? DisplayIndex => Inner.Index;
    /// <summary>元の項目と、辞書の表示用に作った項目を区別します。</summary>
    public StructureDisplayRole Role => Inner.Role switch
    {
        E.ProjectionRole.Node => StructureDisplayRole.Node,
        E.ProjectionRole.MapEntry => StructureDisplayRole.MapEntry,
        E.ProjectionRole.MapKey => StructureDisplayRole.MapKey,
        _ => throw new InvalidOperationException("Unknown display role.")
    };
    /// <summary>表示変換前の項目です。表示用に作った辞書のキーと親では元の辞書要素を返します。</summary>
    public StructureNode GetSourceNode() => new(Inner.Origin.Node, Inner.Origin.Path);
    /// <summary>表示変換前の位置です。実際のキー値が含まれます。</summary>
    public StructurePath GetSourcePath() => Volatile.Read(ref path)
        ?? LazyInitializer.EnsureInitialized(ref path, () => new(Inner.Origin.Path));
    /// <summary>この階層の表示名です。</summary>
    public string Name { get; }
    /// <summary>表示上の親から組み立てた経路です。</summary>
    public string DisplayPath { get; }
    /// <summary>画面上の単一値またはグループです。</summary>
    public StructureNodeKind Kind { get; }
    /// <summary>単一値が null のとき true です。書式が同じでも空文字と区別できます。</summary>
    public bool IsNull { get; }
    /// <summary>単一値が空文字のとき true です。</summary>
    public bool IsEmptyString { get; }
    /// <summary>書式適用後の値と状態の文言です。</summary>
    public string Text { get; }
    /// <summary>この項目自体に発生した変更です。</summary>
    public StructureChangeKind? ChangeKind { get; }
    /// <summary>この項目自体に発生した変更と、その表示状態です。</summary>
    public StructureDisplayChange? DirectChange => ChangeKind is null ? null : RelatedChange;
    /// <summary>直接の変更、またはこの項目を含む祖先の追加・削除や構造変更です。</summary>
    public StructureDisplayChange? RelatedChange { get; }
    /// <summary>左右の構造が変わり、子同士を照合しない境界です。</summary>
    public bool IsBoundary => RelatedChange is not null && Inner.Source.IsBoundary;
    /// <summary>左右の単一値が変わったのに、書式を適用すると同じ文字列になる場合に true です。</summary>
    public bool HasDisplayCollision { get; }
    /// <summary>比較での判定と注記です。単一入力の場合は空文字列です。</summary>
    public string Status { get; }
    /// <summary>表示上の子項目です。</summary>
    public IReadOnlyList<StructureDisplayNode> Children { get; }

    /// <summary>この項目と子孫を深さ優先で列挙します。深さは表示ツリーのルートを基準とします。</summary>
    public IEnumerable<StructureDisplayNode> EnumerateNodes() => Walk(this, valuesOnly: false);

    internal static IEnumerable<StructureDisplayNode> Walk(StructureDisplayNode? root, bool valuesOnly)
    {
        if (root is null) yield break;
        if (!valuesOnly || root.Kind == StructureNodeKind.Scalar) yield return root;
        if (root.Children.Count == 0) yield break;

        // 兄弟の数にかかわらず、各階層で次に読む位置だけを保持する。
        var stack = new Stack<(IReadOnlyList<StructureDisplayNode> Nodes, int Index)>();
        stack.Push((root.Children, 0));
        while (stack.TryPop(out var frame))
        {
            var node = frame.Nodes[frame.Index];
            if (frame.Index + 1 < frame.Nodes.Count) stack.Push((frame.Nodes, frame.Index + 1));
            if (!valuesOnly || node.Kind == StructureNodeKind.Scalar) yield return node;
            if (node.Children.Count > 0) stack.Push((node.Children, 0));
        }
    }
}

internal sealed class DisplayTreeBuilder
{
    internal E.PresentationContext Context { get; }
    internal E.RenderConfiguration Configuration { get; }
    private readonly E.PathFormatConfiguration pathFormat;
    internal DisplayTreeBuilder(E.PresentationContext context, E.RenderConfiguration configuration)
    {
        Context = context;
        Configuration = configuration;
        (Labels, pathFormat) = E.RenderConfiguration.Resolve(configuration, context);
    }

    internal sealed class Item(E.RenderCell cell, string status, bool collision, StructureDisplayChange? change)
    {
        internal E.RenderCell Cell => cell;
        internal string Status => status;
        internal bool HasDisplayCollision => collision;
        internal StructureDisplayChange? RelatedChange => change;
        internal StructureDisplayNode? Result { get; set; }
        internal StructureDisplayNode? Counterpart { get; set; }
    }

    internal E.RenderLabelSet Labels { get; }

    internal StructureDisplayTree Build(E.ProjectedNode? root, E.PresentationConfiguration? presentation,
        Dictionary<E.ProjectedNode, Item>? visible = null)
    {
        if (root is null) return Complete(null);
        var paths = new E.RenderPaths(Context, presentation, Labels, pathFormat);
        var cursor = new E.RenderPathIndex.Cursor();
        var branch = new List<List<StructureDisplayNode>?>();
        StructureDisplayNode? result = null;
        foreach (var (node, depth) in E.ProjectionTraversal.EnumerateRows(root))
        {
            var item = visible?[node];
            var entry = cursor.MoveTo(node, depth);
            var cell = item?.Cell ?? E.RenderCell.From(node, node.Origin.Node, Context, presentation);
            var children = node.ChildCount > 0 ? new List<StructureDisplayNode>(node.ChildCount) : null;
            var output = new StructureDisplayNode(node, paths.Path(entry, depth), paths.Path(entry), cell,
                Labels, depth, item, children);
            if (item is not null) item.Result = output;
            if (depth == 0) result = output;
            else branch[depth - 1]!.Add(output);
            if (branch.Count == depth) branch.Add(children);
            else branch[depth] = children;
        }
        return Complete(result);

        StructureDisplayTree Complete(StructureDisplayNode? node)
            => new(node, new(node, Context, Configuration, Labels, pathFormat));
    }
}
