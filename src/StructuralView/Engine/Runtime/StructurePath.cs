using System.Collections;

namespace Immutive.StructuralView.Engine;

/// <summary>検査ツリーのルートからの不変な相対パスです。</summary>
[System.Diagnostics.DebuggerDisplay("{DebuggerText,nq}")]
internal sealed class StructurePath : IEquatable<StructurePath>, IReadOnlyCollection<PathSegment>
{
    private string DebuggerText => InspectionDebugView.Path(this);
    /// <summary>ルートを表す空パス。</summary>
    public static StructurePath Root { get; } = new();

    // Zero is the uncached sentinel; a genuine zero hash may be recomputed.
    private int cachedHash;

    internal StructurePath() { }

    private StructurePath(StructurePath parent, PathSegment segment)
    {
        Parent = parent;
        LastSegment = segment;
        Count = checked(parent.Count + 1);
    }

    /// <summary>セグメント数。</summary>
    public int Count { get; }
    /// <summary>空パスかどうか。</summary>
    public bool IsRoot => Count == 0;
    /// <summary>末端を除いた親パス。Rootではnull。</summary>
    public StructurePath? Parent { get; }
    /// <summary>末端のセグメント。Rootではnull。</summary>
    public PathSegment? LastSegment { get; }

    /// <summary>末端に比較用セグメントを追加した新しいパスを返します。</summary>
    /// <param name="segment">追加するセグメント。Rootは指定不可。</param>
    public StructurePath Append(PathSegment segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        if (segment is PathSegment.Root)
            throw new ArgumentException("Unsupported path segment.", nameof(segment));
        return new(this, segment);
    }

    /// <summary>root-firstのセグメント列からパスを構築します。</summary>
    /// <param name="segments">Rootを含まないセグメント列。</param>
    public static StructurePath Create(IEnumerable<PathSegment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        var result = Root;
        foreach (var segment in segments)
            result = result.Append(segment);
        return result;
    }

    /// <summary>現在のパスに相対パスを連結します。</summary>
    /// <param name="suffix">追加する相対パス。</param>
    public StructurePath Concat(StructurePath suffix)
    {
        ArgumentNullException.ThrowIfNull(suffix);
        if (IsRoot)
            return suffix;
        var result = this;
        foreach (var segment in suffix)
            result = result.Append(segment);
        return result;
    }

    /// <summary>指定パスが現在のパスの接頭辞か判定します。</summary>
    /// <param name="prefix">比較対象の接頭辞。</param>
    public bool StartsWith(StructurePath prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        return Count >= prefix.Count && AncestorAt(prefix.Count).Equals(prefix);
    }

    /// <summary>指定祖先からの相対パスを取得します。</summary>
    /// <param name="ancestor">現在のパスの接頭辞。</param>
    public StructurePath RelativeTo(StructurePath ancestor)
    {
        ArgumentNullException.ThrowIfNull(ancestor);
        if (!StartsWith(ancestor))
            throw new ArgumentException("The path is not a descendant of the supplied ancestor.", nameof(ancestor));
        if (ancestor.IsRoot)
            return this;
        var length = Count - ancestor.Count;
        if (length == 0)
            return Root;
        var suffix = new PathSegment[length];
        var cursor = this;
        for (int i = length - 1; i >= 0; i--)
        {
            suffix[i] = cursor.LastSegment!;
            cursor = cursor.Parent!;
        }
        return Create(suffix);
    }

    private StructurePath AncestorAt(int count)
    {
        var cursor = this;
        while (cursor.Count > count)
            cursor = cursor.Parent!;
        return cursor;
    }

    /// <summary>末端からルート方向へセグメントを列挙します。</summary>
    public IEnumerable<PathSegment> LeafFirst()
    {
        for (var cursor = this; !cursor.IsRoot; cursor = cursor.Parent!)
            yield return cursor.LastSegment!;
    }

    // 短いパスは親を最大 6 回たどる。深いツリーは配列で逆順にして線形時間で探す。
    internal readonly struct RootFirstSegments
    {
        private readonly StructurePath path;
        private readonly PathSegment[]? buffer;

        internal RootFirstSegments(StructurePath path)
        {
            this.path = path;
            if (path.Count <= 4) return;
            buffer = new PathSegment[path.Count];
            for (int i = buffer.Length - 1; i >= 0; i--)
            {
                buffer[i] = path.LastSegment!;
                path = path.Parent!;
            }
        }

        internal PathSegment this[int index] => buffer is null ? path.AncestorAt(index + 1).LastSegment! : buffer[index];
    }

    /// <summary>root-first順でセグメントを列挙します。</summary>
    public IEnumerator<PathSegment> GetEnumerator()
    {
        var segments = new RootFirstSegments(this);
        for (int i = 0; i < Count; i++)
            yield return segments[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>セグメントの順序と比較用同一性で判定します。</summary>
    /// <param name="other">比較対象。</param>
    public bool Equals(StructurePath? other)
    {
        if (ReferenceEquals(this, other))
            return true;
        if (other is null || Count != other.Count)
            return false;
        var left = this;
        var right = other;
        while (!ReferenceEquals(left, right))
        {
            if (left.IsRoot)
                return true;
            if (!EqualityComparer<PathSegment>.Default.Equals(left.LastSegment!, right.LastSegment!))
                return false;
            left = left.Parent!;
            right = right.Parent!;
        }
        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is StructurePath other && Equals(other);

    // No eager hash computation: direct Diff paths need not hash keys.
    // Leaf-first traversal avoids allocating a temporary buffer.
    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var existing = Volatile.Read(ref cachedHash);
        if (existing != 0) return existing;
        var hash = new HashCode();
        hash.Add(Count);
        for (var cursor = this; !cursor.IsRoot; cursor = cursor.Parent!)
            hash.Add(cursor.LastSegment!);
        int result = hash.ToHashCode();
        Volatile.Write(ref cachedHash, result);
        return result;
    }

    /// <summary>パスが等価か判定します。</summary>
    /// <param name="left">左辺。</param>
    /// <param name="right">右辺。</param>
    public static bool operator ==(StructurePath? left, StructurePath? right)
        => left is null ? right is null : left.Equals(right);
    /// <summary>パスが非等価か判定します。</summary>
    /// <param name="left">左辺。</param>
    /// <param name="right">右辺。</param>
    public static bool operator !=(StructurePath? left, StructurePath? right)
        => !(left == right);
}
