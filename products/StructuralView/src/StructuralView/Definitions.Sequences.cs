using System.Globalization;
using Immutive.StructuralView.Engine.Generated;

namespace Immutive.StructuralView;

public sealed partial class StructureBuilder<T>
{
    /// <summary>読み取り専用コレクションの要素を列挙順の位置で照合します。</summary>
    /// <remarks>辞書や集合には Dictionary、DictionaryValues、SetValues を使ってください。</remarks>
    public StructureRepeat<T, TElement> Repeat<TElement>(string id, Func<T, IReadOnlyCollection<TElement>?> read,
        StructureSchema<TElement> element, Func<CultureInfo, string?>? label = null, int? order = null)
    {
        ArgumentNullException.ThrowIfNull(element);
        builder.RepeatValues(context.NewMember(id), read, element.ReusableElement(), label, order);
        return RegisterRepeat<IReadOnlyCollection<TElement>, TElement>(id, element);
    }

    /// <summary>読み取り専用コレクションの要素を一意なキーで照合します。</summary>
    public StructureRepeat<T, TElement> Repeat<TElement, TKey>(string id, Func<T, IReadOnlyCollection<TElement>?> read,
        Func<TElement, TKey> key, StructureSchema<TElement> element, IEqualityComparer<TKey>? comparer = null,
        string? policyId = null, Func<CultureInfo, string?>? label = null, int? order = null,
        Func<TKey, CultureInfo, string?>? keyLabel = null) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(element);
        builder.Repeat(context.NewMember(id), read, key, element.ReusableSchema(), comparer, policyId, label, order, keyLabel);
        return RegisterRepeat<IReadOnlyCollection<TElement>, TElement>(id, element);
    }

    /// <summary>同じ定義を子要素にも使い、各階層で列挙順の位置を照合します。</summary>
    public StructureRepeat<T, T> RepeatSelf(string id, Func<T, IReadOnlyCollection<T>?> read,
        int? order = null, Func<CultureInfo, string?>? label = null)
    {
        builder.Self(context.NewMember(id), read,
            owner => GeneratedSchemaFactory.Sequence<IReadOnlyCollection<T>?, T>(static x => x!, () => owner.Definition),
            label, order);
        context.RegisterSelf(id, typeof(IReadOnlyCollection<T>));
        return new(HandleContext, HandlePath(id), [], () => context.Owner<T>());
    }

    /// <summary>同じ定義を子要素にも使い、各階層で一意なキーを照合します。</summary>
    public StructureRepeat<T, T> RepeatSelf<TKey>(string id, Func<T, IReadOnlyCollection<T>?> read,
        Func<T, TKey> key, IEqualityComparer<TKey>? comparer = null, string? policyId = null,
        Func<CultureInfo, string?>? label = null, int? order = null,
        Func<TKey, CultureInfo, string?>? keyLabel = null) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        builder.Self(context.NewMember(id), read,
            owner => owner.AsKeyedCollection<IReadOnlyCollection<T>?, T, TKey>(key, comparer, policyId, keyLabel), label, order);
        context.RegisterSelf(id, typeof(IReadOnlyCollection<T>));
        return new(HandleContext, HandlePath(id), [], () => context.Owner<T>());
    }

    /// <summary>各要素を単一値として登録し、列挙順の位置で照合します。</summary>
    /// <typeparam name="TCollection">配列や IReadOnlyCollection を実装するコレクションの宣言型。</typeparam>
    /// <typeparam name="TElement">一つの値として比較する要素の宣言型。</typeparam>
    /// <param name="id">同じ親の下で一意の項目 ID。</param>
    /// <param name="read">必要になったときにコレクションを取得する関数。</param>
    /// <param name="label">UI カルチャに応じて項目名を返す関数。</param>
    /// <param name="order">表示順。小さい値を先に表示します。</param>
    /// <param name="valueLabel">値と UI カルチャから要素の表示名を返す関数。</param>
    /// <remarks>要素は直接値を持ちます。ByIndex は 0 から始まる元の位置を指定します。</remarks>
    public StructureRepeat<T, TElement> RepeatValues<TCollection, TElement>(string id, Func<T, TCollection> read,
        Func<CultureInfo, string?>? label = null, int? order = null,
        Func<TElement, CultureInfo, string?>? valueLabel = null) where TCollection : IReadOnlyCollection<TElement>?
    {
        var scalar = GeneratedSchema<TElement>.ConfiguredScalar(null, null, null, valueLabel);
        builder.RepeatValues(context.NewMember(id), read, scalar, label, order);
        return RegisterValues<TCollection, TElement>(id, scalar);
    }

    /// <summary>各要素を単一値として比較し、一意なキーで照合します。並べ替えも検出します。</summary>
    public StructureRepeat<T, TElement> RepeatValues<TCollection, TElement, TKey>(string id,
        Func<T, TCollection> read, Func<TElement, TKey> key, Func<CultureInfo, string?>? label = null,
        int? order = null, Func<TElement, CultureInfo, string?>? valueLabel = null,
        Func<TKey, CultureInfo, string?>? keyLabel = null)
        where TCollection : IReadOnlyCollection<TElement>? where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        var scalar = GeneratedSchema<TElement>.ConfiguredScalar(null, null, null, valueLabel);
        var sequence = GeneratedSchemaFactory.KeyedSequence<TCollection, TElement, TKey>(
            static items => items!, () => scalar, key,
            keyLabel is null ? null : (value, culture) => keyLabel((TKey)value!, culture));
        builder.Add(context.NewMember(id), read, sequence, label, order);
        return RegisterValues<TCollection, TElement>(id, scalar);
    }

    /// <summary>辞書の各値を単一値として登録し、辞書のキーで照合します。</summary>
    /// <remarks>keyLabel はキーの表示、valueLabel は値の表示にだけ使います。照合には入力の辞書の比較器を使います。</remarks>
    public StructureRepeat<T, TValue> DictionaryValues<TCollection, TKey, TValue>(string id, Func<T, TCollection> read,
        Func<CultureInfo, string?>? label = null, int? order = null,
        Func<TValue, CultureInfo, string?>? valueLabel = null, Func<TKey, CultureInfo, string?>? keyLabel = null)
        where TCollection : IReadOnlyDictionary<TKey, TValue>? where TKey : notnull
    {
        var scalar = GeneratedSchema<TValue>.ConfiguredScalar(null, null, null, valueLabel);
        builder.Map<TCollection, TKey, TValue>(context.NewMember(id), read, scalar, label, order, keyLabel);
        return RegisterValues<TCollection, TValue>(id, scalar);
    }

    /// <summary>辞書の値に子のスキーマを適用します。子の項目は ByKey や All で商品などを選んだ後に指定します。</summary>
    /// <remarks>照合には入力の辞書のキーと比較器を使います。値の型に定義された一覧用のキーは使いません。</remarks>
    public StructureRepeat<T, TValue> Dictionary<TCollection, TKey, TValue>(string id, Func<T, TCollection> read,
        StructureSchema<TValue> element, Func<CultureInfo, string?>? label = null, int? order = null,
        Func<TKey, CultureInfo, string?>? keyLabel = null)
        where TCollection : IReadOnlyDictionary<TKey, TValue>? where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(element);
        builder.Map<TCollection, TKey, TValue>(context.NewMember(id), read, element.ReusableElement(),
            label, order, keyLabel);
        return RegisterRepeat<TCollection, TValue>(id, element);
    }

    /// <summary>集合の各要素を単一値として登録します。</summary>
    /// <remarks>集合の比較器で要素を対応付けてから、実際の値を比較します。列挙順の違いは変更に含めません。</remarks>
    public StructureRepeat<T, TElement> SetValues<TCollection, TElement>(string id, Func<T, TCollection> read,
        Func<CultureInfo, string?>? label = null, int? order = null,
        Func<TElement, CultureInfo, string?>? valueLabel = null) where TCollection : IReadOnlySet<TElement>?
    {
        var scalar = GeneratedSchema<TElement>.ConfiguredScalar(null, null, null, valueLabel);
        builder.Set(context.NewMember(id), read, scalar, label, order);
        return RegisterValues<TCollection, TElement>(id, scalar);
    }

    private StructureRepeat<T, TElement> RegisterValues<TCollection, TElement>(string id, GeneratedSchema<TElement> scalar)
    {
        var element = StructureSchema<TElement>.FromCatalog(scalar.CreateFieldCatalog(new(id)), new(new object()));
        return RegisterRepeat<TCollection, TElement>(id, element);
    }

    private StructureRepeat<T, TElement> RegisterRepeat<TCollection, TElement>(string id, StructureSchema<TElement> element)
    {
        context.Register(id, typeof(TCollection), element, element.Context, repeated: true);
        return new(HandleContext, HandlePath(id), [], element);
    }
}
