using System.Runtime.CompilerServices;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

/// <summary>項目定義から実行時に作成する、繰り返し一つ分の要素の選択条件です。</summary>
public sealed class StructureElementSelector
{
    internal StructureFieldInfo Repeat { get; }
    internal StructureFieldInfo? Condition { get; }
    private readonly E.ElementSelector? selector;
    private readonly Func<E.PresentationConfiguration, E.ElementSelector>? display;

    private StructureElementSelector(StructureFieldInfo repeat, E.ElementSelector selector,
        StructureFieldInfo? condition = null)
        => (Repeat, this.selector, Condition) = (repeat, selector, condition);

    private StructureElementSelector(StructureFieldInfo repeat, StructureFieldInfo condition,
        Func<E.PresentationConfiguration, E.ElementSelector> display)
        => (Repeat, Condition, this.display) = (repeat, condition, display);

    internal E.ElementSelector Resolve<T>(StructureSchema<T> schema) => selector ?? display!(schema.Presentation);

    private static E.FieldReference Scope(StructureFieldInfo repeat)
    {
        ArgumentNullException.ThrowIfNull(repeat);
        if (repeat.Kind != StructureFieldKind.Repeated)
            throw new ArgumentException("Expected a repeated field.", nameof(repeat));
        return repeat.Inner.Reference;
    }

    /// <summary>この繰り返しのすべての要素を選びます。</summary>
    public static StructureElementSelector All(StructureFieldInfo repeat)
        => new(repeat, E.ElementSelector.All(Scope(repeat)));

    /// <summary>元の位置で照合する列から、0 始まりの位置で選びます。</summary>
    public static StructureElementSelector ByIndex(StructureFieldInfo repeat, int index)
    {
        var scope = Scope(repeat);
        if (repeat.Repetition != StructureRepeatKind.Sequence)
            throw new ArgumentException("Index selection requires a positional sequence.", nameof(repeat));
        return new(repeat, E.ElementSelector.ByIndex(scope, index));
    }

    /// <summary>キー付きの列、辞書、集合の要素をキーで選びます。キーの型変換は行いません。</summary>
    public static StructureElementSelector ByKey(StructureFieldInfo repeat, object? key)
    {
        var scope = Scope(repeat);
        if (repeat.KeyType is not { } keyType || key is not null && !keyType.IsInstanceOfType(key))
            throw new ArgumentException("The key type does not match this repeated field.", nameof(key));
        return new(repeat, E.ElementSelector.ByKey(scope, keyType, key));
    }

    /// <summary>多次元配列の Cells から各次元の添字で一つの要素を選びます。</summary>
    public static StructureElementSelector ByCoordinate(StructureFieldInfo repeat, params int[] indices)
    {
        var scope = Scope(repeat);
        if (repeat.Repetition != StructureRepeatKind.Map || repeat.KeyType != typeof(E.ResultArray<int>))
            throw new ArgumentException("Expected a multidimensional array's Cells scope.", nameof(repeat));
        return new(repeat, E.ElementSelector.ByCoordinate(scope, indices));
    }

    /// <summary>繰り返し内の単一値を、宣言された型のまま判定して要素を選びます。</summary>
    public static StructureElementSelector Where<TValue>(StructureFieldInfo repeat,
        StructureFieldInfo field, Func<TValue, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.ValueType != typeof(TValue))
            throw new ArgumentException("The predicate type does not match the field.", nameof(field));
        return new(repeat, E.ElementSelector.Where(Scope(repeat), field.Inner.Reference, predicate), field);
    }

    /// <summary>繰り返し内の単一値を、指定したスタイルで書式化した文字列で判定します。</summary>
    public static StructureElementSelector WhereDisplayValue(StructureFieldInfo repeat,
        StructureFieldInfo field, StructureStyle style, Func<string, bool> predicate)
    {
        var scope = Scope(repeat);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(predicate);
        if (field.Kind != StructureFieldKind.Scalar)
            throw new ArgumentException("Expected a scalar predicate field.", nameof(field));
        var context = style.Context();
        // 同じ条件を複数の選択で共有しても、一つの要素の判定は一度だけにする。
        var filters = new ConditionalWeakTable<E.PresentationConfiguration, E.ElementSelector>();
        E.ElementSelector Create(E.PresentationConfiguration defaults) => E.ElementSelector.WhereDisplayValue(
            scope, field.Inner.Reference, context, predicate, style.Configuration(defaults).Presentation);
        return new(repeat, field, defaults => filters.GetValue(defaults, Create));
    }
}

public sealed partial class StructureSchema<T>
{
    /// <summary>項目定義と繰り返しごとの条件から、Select に渡す指定を作ります。</summary>
    /// <remarks>単一値までの繰り返しを外側から順に指定してください。Select で経路と条件を検証します。</remarks>
    public StructureSelection<T> GetSelection(StructureFieldInfo field, params StructureElementSelector[] selectors)
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(selectors);
        if (field.Kind != StructureFieldKind.Scalar)
            throw new ArgumentException("Expected a scalar field.", nameof(field));
        var selection = new MetadataSelection(field, selectors.ToArray());
        selection.Validate(this);
        return selection;
    }

    private sealed class MetadataSelection(StructureFieldInfo field, StructureElementSelector[] selectors)
        : StructureSelection<T>
    {
        internal void Validate(StructureSchema<T> schema)
        {
            schema.ValidateMetadataParent(field);
            foreach (var selector in selectors)
            {
                ArgumentNullException.ThrowIfNull(selector);
                schema.ValidateMetadataParent(selector.Repeat);
                schema.ValidateMetadataParent(selector.Condition);
            }
        }

        internal override E.FieldSelection Bind(DefinitionContext target)
        {
            var schema = target.Owner<T>();
            Validate(schema);
            return new(field.ValueType!, field.Inner.Reference, selectors.Select(s => s.Resolve(schema)).ToArray());
        }
    }
}
