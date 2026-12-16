using System.Globalization;
using E = Immutive.StructuralView.Engine;
using G = Immutive.StructuralView.Engine.Generated;

namespace Immutive.StructuralView;

/// <summary>相互に参照する定義を、すべての宣言が揃ってから組み立てます。</summary>
/// <remarks>
/// 宣言どうしを GroupReference、RepeatReference、DictionaryReference で結び、完成した Schema を使います。
/// 定義中に他の宣言の Schema は取得しません。入力のオブジェクトは不変、非循環とします。
/// </remarks>
public sealed class StructureDeclaration<T>
{
    private readonly Lazy<E.FieldSchema<T>> definition;
    private readonly Lazy<StructureSchema<T>> schema;
    internal DefinitionContext Context { get; } = new(new object());
    internal G.GeneratedSchema<T> Reference { get; }

    /// <summary>入力を読まずに、必要になった時点で一度だけ実行する定義を登録します。</summary>
    public StructureDeclaration(string id, Action<StructureBuilder<T>> define)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(define);
        definition = new(() => E.FieldSchema<T>.Declare(builder => define(new(builder, Context))));
        // Bind では同じ定義に戻ったとき、構築中の計画を共有する。子のカタログをここで作ると
        // 相互参照する二つの Lazy が互いの初期化を待ってしまう。
        Reference = G.GeneratedSchema<T>.FromBinder((plan, address) => definition.Value.Definition.Bind(plan, address));
        schema = new(() => StructureSchema<T>.FromSchema(id, definition.Value, Context));
    }

    /// <summary>この宣言を起点に選択、取得、比較できるスキーマです。</summary>
    public StructureSchema<T> Schema => schema.Value;

    internal Func<object?, CultureInfo, string?> KeyLabel<TKey>(Func<T, TKey> key)
    {
        var formatter = new Lazy<Func<object?, CultureInfo, string?>?>(() => definition.Value.KeyLabel(key));
        return (value, culture) => formatter.Value?.Invoke(value, culture);
    }
}

public sealed partial class StructureBuilder<T>
{
    /// <summary>相互参照する宣言をグループとして配置します。</summary>
    public StructureGroup<T, TGroup> GroupReference<TGroup>(string id, Func<T, TGroup> read,
        StructureDeclaration<TGroup> group, Func<CultureInfo, string?>? label = null, int? order = null)
    {
        ArgumentNullException.ThrowIfNull(group);
        builder.Add(context.NewMember(id), read, group.Reference, label, order);
        return RegisterGroupReference<TGroup, TGroup>(id, group);
    }

    /// <summary>相互参照する値型の宣言を null 許容のグループとして配置します。</summary>
    public StructureGroup<T, TGroup> GroupReference<TGroup>(string id, Func<T, TGroup?> read,
        StructureDeclaration<TGroup> group, Func<CultureInfo, string?>? label = null, int? order = null)
        where TGroup : struct
    {
        ArgumentNullException.ThrowIfNull(group);
        builder.Add(context.NewMember(id), read, G.GeneratedSchemaFactory.Nullable(() => group.Reference), label, order);
        return RegisterGroupReference<TGroup?, TGroup>(id, group);
    }

    private StructureGroup<T, TGroup> RegisterGroupReference<TDeclared, TGroup>(string id, StructureDeclaration<TGroup> group)
    {
        context.RegisterReference(id, typeof(TDeclared), group);
        return new(new(HandleContext, HandlePath(id), [], null, declaration: group));
    }

    /// <summary>相互参照する宣言を位置で照合する繰り返しに使います。</summary>
    public StructureRepeat<T, TElement> RepeatReference<TElement>(string id, Func<T, IReadOnlyCollection<TElement>?> read,
        StructureDeclaration<TElement> element, Func<CultureInfo, string?>? label = null, int? order = null)
    {
        ArgumentNullException.ThrowIfNull(element);
        builder.RepeatValues(context.NewMember(id), read, element.Reference, label, order);
        return RegisterRepeatReference<IReadOnlyCollection<TElement>, TElement>(id, element);
    }

    /// <summary>相互参照する宣言をキーで照合する繰り返しに使います。</summary>
    public StructureRepeat<T, TElement> RepeatReference<TElement, TKey>(string id,
        Func<T, IReadOnlyCollection<TElement>?> read, Func<TElement, TKey> key,
        StructureDeclaration<TElement> element, Func<CultureInfo, string?>? label = null, int? order = null,
        Func<TKey, CultureInfo, string?>? keyLabel = null)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(key);
        var sequence = G.GeneratedSchemaFactory.KeyedSequence<IReadOnlyCollection<TElement>?, TElement, TKey>(
            static values => values!, () => element.Reference, key,
            keyLabel is null ? element.KeyLabel(key) : (value, culture) => keyLabel((TKey)value!, culture));
        builder.Add(context.NewMember(id), read, sequence, label, order);
        return RegisterRepeatReference<IReadOnlyCollection<TElement>, TElement>(id, element);
    }

    /// <summary>相互参照する宣言を辞書の値に使います。</summary>
    public StructureRepeat<T, TValue> DictionaryReference<TCollection, TKey, TValue>(string id,
        Func<T, TCollection> read, StructureDeclaration<TValue> element, Func<CultureInfo, string?>? label = null,
        int? order = null, Func<TKey, CultureInfo, string?>? keyLabel = null)
        where TCollection : IReadOnlyDictionary<TKey, TValue>? where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(element);
        builder.Map<TCollection, TKey, TValue>(context.NewMember(id), read, element.Reference, label, order, keyLabel);
        return RegisterRepeatReference<TCollection, TValue>(id, element);
    }

    private StructureRepeat<T, TValue> RegisterRepeatReference<TCollection, TValue>(string id,
        StructureDeclaration<TValue> element)
    {
        context.RegisterReference(id, typeof(TCollection), element, repeated: true);
        return new(HandleContext, HandlePath(id), [], () => element.Schema);
    }
}
