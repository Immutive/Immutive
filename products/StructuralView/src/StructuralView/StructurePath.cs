using System.Collections;
using System.Globalization;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

/// <summary>実データの位置。表示名と独立し、キーの比較規則を保持します。</summary>
public sealed class StructurePath : IEquatable<StructurePath>, IReadOnlyList<StructurePathSegment>
{
    internal E.StructurePath Inner { get; }
    private StructurePathSegment[]? segments;
    private StructurePathSegment[] Segments => Volatile.Read(ref segments) ??
        LazyInitializer.EnsureInitialized(ref segments, CreateSegments);

    private StructurePathSegment[] CreateSegments()
        => Inner.Select(static segment => new StructurePathSegment(segment)).ToArray();

    internal StructurePath(E.StructurePath inner) => Inner = inner;

    /// <summary>ルートの位置です。</summary>
    public static StructurePath Root { get; } = new(E.StructurePath.Root);
    /// <summary>経路要素数です。</summary>
    public int Count => Inner.Count;
    /// <summary>ルートからの経路要素です。</summary>
    public StructurePathSegment this[int index] => Segments[index];
    /// <summary>ルートならtrueです。</summary>
    public bool IsRoot => Inner.IsRoot;
    /// <summary>親の位置です。ルートではnullです。</summary>
    public StructurePath? Parent => Inner.Parent is { } parent ? new(parent) : null;
    /// <summary>末尾の要素です。ルートでは null です。</summary>
    public StructurePathSegment? LastSegment => Inner.LastSegment is { } last
        ? Volatile.Read(ref segments) is { } cache ? cache[^1] : new(last)
        : null;

    /// <summary>ルート側から順に並んだ経路要素から位置を作ります。空ならルートを返します。</summary>
    public static StructurePath Create(IEnumerable<StructurePathSegment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        var path = E.StructurePath.Root;
        foreach (var segment in segments)
        {
            ArgumentNullException.ThrowIfNull(segment);
            path = path.Append(segment.Inner);
        }
        return path.IsRoot ? Root : new(path);
    }

    /// <summary>元のキーの照合規則を保ったまま、末尾に経路要素を一つ追加します。</summary>
    public StructurePath Append(StructurePathSegment segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        return new(Inner.Append(segment.Inner));
    }

    /// <summary>メンバー ID を末尾に追加します。</summary>
    public StructurePath AppendMember(string memberId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        return new(Inner.Append(new E.PathSegment.Member(memberId)));
    }

    /// <summary>位置で照合する一覧の、選択前の 0 始まりの位置を末尾に追加します。</summary>
    public StructurePath AppendIndex(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return new(Inner.Append(new E.PathSegment.Index(index)));
    }

    /// <summary>一覧や辞書のキー、または集合の要素を末尾に追加します。</summary>
    /// <remarks>キーの宣言型、比較器と規則 ID は照合対象に合わせます。集合では null も指定できます。</remarks>
    public StructurePath AppendKey<TKey>(TKey key, IEqualityComparer<TKey>? comparer = null, string? policyId = null)
        => new(Inner.Append(E.PathSegment.Key.CreateSetElement(key, comparer, policyId)));

    /// <summary>この位置を起点に、相対位置を連結します。</summary>
    public StructurePath Concat(StructurePath suffix)
    {
        ArgumentNullException.ThrowIfNull(suffix);
        return IsRoot ? suffix : suffix.IsRoot ? this : new(Inner.Concat(suffix.Inner));
    }

    /// <summary>指定した祖先からの相対位置を返します。同じ位置ならルートです。</summary>
    /// <exception cref="ArgumentException">この位置が指定した祖先の配下にありません。</exception>
    public StructurePath RelativeTo(StructurePath ancestor)
    {
        ArgumentNullException.ThrowIfNull(ancestor);
        var relative = Inner.RelativeTo(ancestor.Inner);
        return relative.IsRoot ? Root : ReferenceEquals(relative, Inner) ? this : new(relative);
    }

    /// <summary>経路要素を末尾からルートに向かって列挙します。</summary>
    public IEnumerable<StructurePathSegment> LeafFirst()
    {
        for (int i = Count - 1; i >= 0; i--) yield return this[i];
    }

    /// <summary>指定位置の配下か判定します。</summary>
    public bool StartsWith(StructurePath ancestor)
    {
        ArgumentNullException.ThrowIfNull(ancestor);
        return Inner.StartsWith(ancestor.Inner);
    }
    /// <inheritdoc/>
    public bool Equals(StructurePath? other) => other is not null && Inner.Equals(other.Inner);
    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is StructurePath path && Equals(path);
    /// <inheritdoc/>
    public override int GetHashCode() => Inner.GetHashCode();
    /// <summary>確認用の文字列を返します。保存・同一性判定には使用しません。</summary>
    public override string ToString() => "$" + string.Concat(Inner.Select(segment => segment switch
    {
        E.PathSegment.Member member => "." + member.Id,
        E.PathSegment.Index index => "[" + index.Position.ToString(CultureInfo.InvariantCulture) + "]",
        E.PathSegment.Key { Value: E.ResultArray<int> indices } =>
            "[" + string.Join(",", indices.Select(i => i.ToString(CultureInfo.InvariantCulture))) + "]",
        E.PathSegment.Key key => "[" + Convert.ToString(key.Value, CultureInfo.InvariantCulture) + "]",
        _ => ""
    }));
    /// <inheritdoc/>
    public IEnumerator<StructurePathSegment> GetEnumerator() => ((IEnumerable<StructurePathSegment>)Segments).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>位置を構成する要素の種類です。</summary>
public enum StructurePathSegmentKind
{
    /// <summary>名前付きメンバー。</summary>
    Member,
    /// <summary>位置で照合する要素。</summary>
    Index,
    /// <summary>キーで照合する要素。</summary>
    Key
}

/// <summary>型を保ったメンバー、位置、キーの情報です。</summary>
public sealed class StructurePathSegment
{
    // 再構築に必要な照合規則だけを残す。表示名や書式の関数は保持しない。
    private readonly E.IInspectionEquality? keyPolicy;
    internal E.PathSegment Inner => Kind switch
    {
        StructurePathSegmentKind.Member => new E.PathSegment.Member(MemberId!),
        StructurePathSegmentKind.Index => new E.PathSegment.Index(Index!.Value),
        _ => new E.PathSegment.Key(Key, keyPolicy!)
    };

    internal StructurePathSegment(E.PathSegment segment)
    {
        Kind = segment switch
        {
            E.PathSegment.Member => StructurePathSegmentKind.Member,
            E.PathSegment.Index => StructurePathSegmentKind.Index,
            E.PathSegment.Key => StructurePathSegmentKind.Key,
            _ => throw new ArgumentException("A path cannot contain the root.", nameof(segment))
        };
        MemberId = (segment as E.PathSegment.Member)?.Id;
        Index = (segment as E.PathSegment.Index)?.Position;
        Key = (segment as E.PathSegment.Key)?.Value;
        keyPolicy = (segment as E.PathSegment.Key)?.Policy;
    }
    /// <summary>要素の種類です。</summary>
    public StructurePathSegmentKind Kind { get; }
    /// <summary>メンバーの安定した識別子です。</summary>
    public string? MemberId { get; }
    /// <summary>0から始まる元の位置です。</summary>
    public int? Index { get; }
    /// <summary>元のキー値です。</summary>
    public object? Key { get; }
    /// <summary>キーの宣言型です。</summary>
    public Type? KeyType => keyPolicy?.ValueType;
}
