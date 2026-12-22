using System.Collections.Immutable;

namespace Immutive.StructuralView.Engine;

/// <summary>元の比較で検出された差分。表示・投影の変更は差分に含めません。</summary>
internal abstract record Change
{
    /// <summary>差分の論理アドレス。</summary>
    public StructurePath Path { get; }
    private Change(StructurePath path) => Path = path ?? throw new ArgumentNullException(nameof(path));
    internal abstract bool IsStructural { get; }

    private static void ValidateNode(StructurePath path, StructureNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!(path.LastSegment ?? PathSegment.Root.Instance).Equals(node.Segment))
            throw new ArgumentException("The payload must correspond to the logical path.", nameof(node));
    }

    private static int? ValidatePosition(StructurePath path, int? index)
    {
        if (path.IsRoot) throw new ArgumentException("A root cannot be added or removed.", nameof(path));
        if (index is < 0) throw new ArgumentOutOfRangeException(nameof(index));
        if (path.LastSegment is PathSegment.Index position)
        {
            if (index is not null && index != position.Position)
                throw new ArgumentException("The position differs from the path index.", nameof(index));
            return position.Position;
        }
        if (index is not null && path.LastSegment is not PathSegment.Key)
            throw new ArgumentException("A member has no collection position.", nameof(index));
        return index;
    }

    /// <summary>変更後に存在し変更前には存在しない部分木。</summary>
    [System.Diagnostics.DebuggerDisplay("{DebuggerText,nq}")]
    public sealed record Added : Change
    {
        private string DebuggerText => InspectionDebugView.Change(this);
        /// <summary>変更後の元ノード。</summary>
        public StructureNode After { get; }
        private readonly int? position;
        /// <summary>順序付きコレクションでの変更後の元位置。それ以外はnull。</summary>
        public int? AfterIndex => Path.LastSegment is PathSegment.Index index ? index.Position : position;
        internal Added(StructurePath path, StructureNode after, int? afterIndex = null) : base(path)
        {
            ValidateNode(path, after);
            var validated = ValidatePosition(path, afterIndex);
            position = path.LastSegment is PathSegment.Index ? null : validated;
            After = after;
        }
        internal override bool IsStructural => true;
    }

    /// <summary>変更前に存在し変更後には存在しない部分木。</summary>
    [System.Diagnostics.DebuggerDisplay("{DebuggerText,nq}")]
    public sealed record Removed : Change
    {
        private string DebuggerText => InspectionDebugView.Change(this);
        /// <summary>変更前の元ノード。</summary>
        public StructureNode Before { get; }
        private readonly int? position;
        /// <summary>順序付きコレクションでの変更前の元位置。それ以外はnull。</summary>
        public int? BeforeIndex => Path.LastSegment is PathSegment.Index index ? index.Position : position;
        internal Removed(StructurePath path, StructureNode before, int? beforeIndex = null) : base(path)
        {
            ValidateNode(path, before);
            var validated = ValidatePosition(path, beforeIndex);
            position = path.LastSegment is PathSegment.Index ? null : validated;
            Before = before;
        }
        internal override bool IsStructural => true;
    }

    /// <summary>対応する元ノードの値・構造境界・比較ポリシーの変更。</summary>
    [System.Diagnostics.DebuggerDisplay("{DebuggerText,nq}")]
    public sealed record Modified : Change
    {
        private string DebuggerText => InspectionDebugView.Change(this);
        /// <summary>変更前の元ノード。</summary>
        public StructureNode Before { get; }
        /// <summary>変更後の元ノード。</summary>
        public StructureNode After { get; }
        /// <summary>比較ポリシーの変更種別。</summary>
        public CollectionPolicyChange PolicyChanges =>
            Before is StructureNode.Group b && After is StructureNode.Group a
                ? b.GetPolicyChanges(a) : CollectionPolicyChange.None;

        internal Modified(StructurePath path, StructureNode before, StructureNode after) : base(path)
        {
            ValidateNode(path, before);
            ValidateNode(path, after);
            Before = before;
            After = after;
        }
        internal override bool IsStructural => Before is StructureNode.Group || After is StructureNode.Group;
    }

    /// <summary>残存するキーの相対順序の変更。挿入・削除や移動パッチを表しません。</summary>
    [System.Diagnostics.DebuggerDisplay("{DebuggerText,nq}")]
    public sealed record Reordered : Change
    {
        private string DebuggerText => InspectionDebugView.Change(this);
        /// <summary>変更前の残存キー順序。</summary>
        public ResultArray<PathSegment.Key> BeforeOrder { get; }
        /// <summary>変更後の残存キー順序。</summary>
        public ResultArray<PathSegment.Key> AfterOrder { get; }
        internal Reordered(StructurePath path, ImmutableArray<PathSegment.Key> beforeOrder,
            ImmutableArray<PathSegment.Key> afterOrder) : base(path)
        {
            if (beforeOrder.IsDefault || afterOrder.IsDefault)
                throw new ArgumentException("Reordered key arrays must be initialized.");
            if (beforeOrder.Length != afterOrder.Length || beforeOrder.Length < 2)
                throw new ArgumentException("Reordered keys must contain at least two surviving identities.");
            var first = beforeOrder[0] ?? throw new ArgumentException("Null key segment.");
            var remaining = new HashSet<PathSegment.Key>(beforeOrder.Length);
            foreach (var key in beforeOrder)
                if (key is null || key.Value is null || !InspectionIdentity.SamePolicy(first.Policy, key.Policy) || !remaining.Add(key))
                    throw new ArgumentException("Reordered keys require a common policy and unique non-null values.");
            bool changed = false;
            for (int i = 0; i < afterOrder.Length; i++)
            {
                var key = afterOrder[i];
                if (key is null || key.Value is null || !remaining.Remove(key))
                    throw new ArgumentException("Reordered keys must have the same surviving identities.");
                changed |= !beforeOrder[i].Equals(key);
            }
            if (!changed) throw new ArgumentException("Relative order must change.");
            BeforeOrder = new(beforeOrder);
            AfterOrder = new(afterOrder);
        }

        /// <inheritdoc/>
        public bool Equals(Reordered? other) => ReferenceEquals(this, other) ||
            other is not null && base.Equals(other) &&
            BeforeOrder.Equals(other.BeforeOrder) &&
            AfterOrder.Equals(other.AfterOrder);

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(base.GetHashCode());
            hash.Add(BeforeOrder.Length);
            foreach (var key in BeforeOrder) hash.Add(key);
            hash.Add(AfterOrder.Length);
            foreach (var key in AfterOrder) hash.Add(key);
            return hash.ToHashCode();
        }

        internal override bool IsStructural => true;
    }
}
