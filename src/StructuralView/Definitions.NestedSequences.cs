using System.Globalization;
using Immutive.StructuralView.Engine.Generated;

namespace Immutive.StructuralView;

public static partial class StructureSchema
{
    /// <summary>単一値の一覧そのものを定義し、その中の要素を選ぶための指定を返します。</summary>
    /// <remarks>別の一覧の要素としても使えます。照合は列挙順の位置によります。</remarks>
    public static StructureSchema<TCollection> SequenceValues<TCollection, TElement>(string id,
        out StructureRepeat<TCollection, TElement> items, Func<TElement, CultureInfo, string?>? valueLabel = null)
        where TCollection : IReadOnlyCollection<TElement>?
    {
        var scalar = GeneratedSchema<TElement>.ConfiguredScalar(null, null, null, valueLabel);
        var element = StructureSchema<TElement>.FromCatalog(scalar.CreateFieldCatalog(new(id)), new(new object()));
        return Sequence(id, scalar, element, out items);
    }

    /// <summary>グループや一覧を要素として持つ一覧そのものを定義し、列挙順の位置で照合します。</summary>
    public static StructureSchema<TCollection> Sequence<TCollection, TElement>(string id, StructureSchema<TElement> element,
        out StructureRepeat<TCollection, TElement> items) where TCollection : IReadOnlyCollection<TElement>?
    {
        ArgumentNullException.ThrowIfNull(element);
        return Sequence(id, element.ReusableElement(), element, out items);
    }

    private static StructureSchema<TCollection> Sequence<TCollection, TElement>(string id, GeneratedSchema<TElement> definition,
        StructureSchema<TElement> element, out StructureRepeat<TCollection, TElement> items)
        where TCollection : IReadOnlyCollection<TElement>?
    {
        var sequence = GeneratedSchemaFactory.Sequence<TCollection, TElement>(static values => values!, () => definition);
        var schema = StructureSchema<TCollection>.FromElement(id, sequence);
        items = new(schema.Context, DefinitionPath.Members([]), [], element);
        return schema;
    }

    /// <summary>グループを要素として持つ一覧そのものを定義し、各要素の一意なキーで照合します。</summary>
    public static StructureSchema<TCollection> Sequence<TCollection, TElement, TKey>(string id, Func<TElement, TKey> key,
        StructureSchema<TElement> element, out StructureRepeat<TCollection, TElement> items,
        IEqualityComparer<TKey>? comparer = null, string? policyId = null, Func<TKey, CultureInfo, string?>? keyLabel = null)
        where TCollection : IReadOnlyCollection<TElement>? where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(element);
        var sequence = element.ReusableSchema().AsKeyedCollection<TCollection, TElement, TKey>(key, comparer, policyId, keyLabel);
        var schema = StructureSchema<TCollection>.FromElement(id, sequence);
        items = new(schema.Context, DefinitionPath.Members([]), [], element);
        return schema;
    }
}
