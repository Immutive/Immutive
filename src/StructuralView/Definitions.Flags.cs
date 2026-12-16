using System.Globalization;
using E = Immutive.StructuralView.Engine;
using G = Immutive.StructuralView.Engine.Generated;

namespace Immutive.StructuralView;

/// <summary>Flags 列挙値のビットごとの表示名を、一つの表記にまとめます。</summary>
public static class StructureFlags
{
    /// <summary>繰り返しの要素にも使えるビット集合と、個々のビットを選ぶ指定を作ります。</summary>
    public static StructureSchema<TEnum> Set<TEnum>(string id, out StructureRepeat<TEnum, TEnum> bits,
        Func<TEnum, CultureInfo, string?>? valueLabel = null) where TEnum : struct, Enum
        => Create(id, G.GeneratedSchemaFactory.Flags(valueLabel), valueLabel, out bits);

    /// <summary>繰り返しの要素に null も含むビット集合と、個々のビットを選ぶ指定を作ります。</summary>
    public static StructureSchema<TEnum?> NullableSet<TEnum>(string id, out StructureRepeat<TEnum?, TEnum> bits,
        Func<TEnum, CultureInfo, string?>? valueLabel = null) where TEnum : struct, Enum
    {
        var flags = G.GeneratedSchemaFactory.Flags(valueLabel);
        return Create(id, G.GeneratedSchemaFactory.Nullable(() => flags), valueLabel, out bits);
    }

    private static StructureSchema<TValue> Create<TValue, TEnum>(string id, G.GeneratedSchema<TValue> set,
        Func<TEnum, CultureInfo, string?>? valueLabel, out StructureRepeat<TValue, TEnum> bits) where TEnum : struct, Enum
    {
        var scalar = G.GeneratedSchema<TEnum>.ConfiguredScalar(null, null, null, valueLabel);
        var bit = StructureSchema<TEnum>.FromCatalog(scalar.CreateFieldCatalog(new(id)), new(new object()));
        return StructureSchema<TValue>.FromElement(id, set, bit, out bits);
    }

    /// <summary>単一値や辞書キーを値の小さいビットから順に表示します。0 には 0 自体の表示名を使います。</summary>
    public static string Format<TEnum>(TEnum value, CultureInfo culture,
        Func<TEnum, CultureInfo, string?>? valueLabel = null) where TEnum : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(culture);
        var bits = E.FlagBits<TEnum>.Read(value);
        if (bits == 0 || (bits & (bits - 1)) == 0)
            return valueLabel?.Invoke(value, culture) ?? value.ToString();
        var labels = new List<string>();
        while (bits != 0)
        {
            var flag = E.FlagBits<TEnum>.FromBits(E.InspectionRuntime.TakeLowestBit(ref bits));
            labels.Add(valueLabel?.Invoke(flag, culture) ?? flag.ToString());
        }
        return string.Join(culture.TextInfo.ListSeparator + " ", labels);
    }
}

public sealed partial class StructureSchema<T>
{
    // 要素そのものが繰り返しの場合、オブジェクトとして Extend できる定義とは区別する。
    private G.GeneratedSchema<T>? RepeatedElement { get; init; }

    internal static StructureSchema<T> FromElement<TElement>(string id, G.GeneratedSchema<T> definition,
        StructureSchema<TElement> element, out StructureRepeat<T, TElement> items)
    {
        var root = DefinitionPath.Members([]);
        var context = new DefinitionContext(new object());
        context.SetChildSchema(root, element);
        context.ImportChild(root.Element(), element.Context);
        var schema = FromRepeatedDefinition(id, definition, context);
        items = new(context, root, [], element);
        return schema;
    }

    private static StructureSchema<T> FromRepeatedDefinition(string id, G.GeneratedSchema<T> definition,
        DefinitionContext context)
    {
        var catalog = definition.BuildCatalog(new(id), null, context.FixedFieldIds);
        context.RequireAvailableIds(catalog);
        catalog = context.ConfigureCatalog(catalog);
        return new(catalog, context, null, catalog.InspectStructure, catalog.CompareStructure)
            { RepeatedElement = definition };
    }

    internal G.GeneratedSchema<T> ReusableElement() => RepeatedElement ?? ReusableSchema().Definition;
}

public sealed partial class StructureBuilder<T>
{
    /// <summary>集合の各要素に同じ定義を適用します。要素の照合には集合の比較器を使います。</summary>
    public StructureRepeat<T, TElement> Set<TCollection, TElement>(string id, Func<T, TCollection> read,
        StructureSchema<TElement> element, Func<CultureInfo, string?>? label = null, int? order = null,
        Func<TElement, CultureInfo, string?>? keyLabel = null) where TCollection : IReadOnlySet<TElement>?
    {
        ArgumentNullException.ThrowIfNull(element);
        var definition = element.ReusableElement();
        var set = G.GeneratedSchemaFactory.Set<TCollection, TElement>(static values => values!, () => definition,
            keyLabel is null ? null : (key, culture) => keyLabel((TElement)key!, culture), null);
        builder.Add(context.NewMember(id), read, set, label, order);
        return RegisterRepeat<TCollection, TElement>(id, element);
    }

    /// <summary>有効な各ビットを列挙値の集合として登録します。0 は空集合になります。</summary>
    public StructureRepeat<T, TEnum> Flags<TEnum>(string id, Func<T, TEnum> read,
        Func<CultureInfo, string?>? label = null, int? order = null,
        Func<TEnum, CultureInfo, string?>? valueLabel = null) where TEnum : struct, Enum
    {
        builder.Add(context.NewMember(id), read, G.GeneratedSchemaFactory.Flags(valueLabel), label, order);
        return RegisterValues<TEnum, TEnum>(id, G.GeneratedSchema<TEnum>.ConfiguredScalar(null, null, null, valueLabel));
    }

    /// <summary>null と空集合を区別し、有効な各ビットを列挙値の集合として登録します。</summary>
    public StructureRepeat<T, TEnum> Flags<TEnum>(string id, Func<T, TEnum?> read,
        Func<CultureInfo, string?>? label = null, int? order = null,
        Func<TEnum, CultureInfo, string?>? valueLabel = null) where TEnum : struct, Enum
    {
        var flags = G.GeneratedSchemaFactory.Flags(valueLabel);
        builder.Add(context.NewMember(id), read, G.GeneratedSchemaFactory.Nullable(() => flags), label, order);
        return RegisterValues<TEnum?, TEnum>(id, G.GeneratedSchema<TEnum>.ConfiguredScalar(null, null, null, valueLabel));
    }
}
