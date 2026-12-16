using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

/// <summary>繰り返しの要素名に使う値です。照合方法と元の経路はそのままです。</summary>
public sealed class StructureDisplayKey
{
    private StructureDisplayKey(E.DisplayKeyKind kind, string? memberId = null) => Rule = new(kind, memberId);
    internal E.DisplayKeyRule Rule { get; }

    /// <summary>元のキーまたは位置を表示します。親の設定を個別の経路で取り消す場合にも使えます。</summary>
    public static StructureDisplayKey Identity { get; } = new(E.DisplayKeyKind.Identity);

    /// <summary>元の一覧内での位置を表示します。先頭は 0 です。</summary>
    public static StructureDisplayKey SourceIndex { get; } = new(E.DisplayKeyKind.SourceIndex);

    /// <summary>表示順を変更し、非表示項目を除いた後の位置を表示します。先頭は 0 です。</summary>
    public static StructureDisplayKey DisplayIndex { get; } = new(E.DisplayKeyKind.ProjectedIndex);

    /// <summary>要素の直下の項目を表示名に使います。表示上隠した項目も参照します。</summary>
    public static StructureDisplayKey FromMember(string memberId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        return new(E.DisplayKeyKind.Member, memberId);
    }

    /// <summary>繰り返しの直下の単一値を検証し、その項目を表示名に使います。</summary>
    public static StructureDisplayKey FromMember<T, TElement, TValue>(StructureRepeat<T, TElement> repeat,
        StructureField<TElement, TValue> field)
    {
        ArgumentNullException.ThrowIfNull(repeat);
        ArgumentNullException.ThrowIfNull(field);
        if (field.Path.Steps is not [string id])
            throw new ArgumentException("Expected a direct member of the element.", nameof(field));
        field.Validate(repeat.Element.Context);
        return FromMember(id);
    }
}

/// <summary>繰り返しの表示方法です。</summary>
public enum StructureCollectionDisplay
{
    /// <summary>元の形を保ちます。</summary>
    Original,
    /// <summary>キー付きの一覧を表示位置で番号付けします。</summary>
    List,
    /// <summary>辞書の要素をキーと値に分けて表示します。</summary>
    Entries
}
