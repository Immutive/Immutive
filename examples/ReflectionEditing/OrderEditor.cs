using System.Collections.Immutable;
using System.Reflection;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;
using LegacyOrders;

namespace ReflectionEditing;

// This adapter owns the mapping. Bind once per schema and reuse it across sessions.
// 対応関係はアプリで定義し、スキーマの解決結果をセッション間で共有する。
internal sealed class OrderEditor
{
    private readonly Func<Order, ImmutableArray<Line>, Order> replace;
    private readonly StructureSchema<Line> element;
    internal StructureSchema<Order> Schema { get; }

    internal OrderEditor(Func<Order, ImmutableArray<Line>, Order> replace)
    {
        this.replace = replace ?? throw new ArgumentNullException(nameof(replace));
        RequireShape<Line>(nameof(Line.Id), nameof(Line.Price), nameof(Line.Quantity));
        var source = StructureSchema.From<Order>("shipment");
        var rows = source.GetRepeat<Line>(nameof(Order.Parcels));
        Schema = source.WithKey(rows, rows.Element.GetField(x => x.Id), policyId: "parcel-id");
        element = Schema.GetRepeat<Line>(nameof(Order.Parcels)).Element;
        _ = element.GetField(x => x.Price);
        _ = element.GetField(x => x.Quantity);
    }

    // Only sealed, single-constructor DTOs with exactly the mapped backing fields.
    // 非公開の追加状態や複数のコンストラクタがある場合は明示的な対応が必要。
    internal static void RequireShape<T>(params string[] members)
    {
        var type = typeof(T);
        var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (!type.IsSealed || type.BaseType != typeof(object) || type.GetConstructors() is not [var ctor] ||
            fields.Length != members.Length || ctor.GetParameters().Length != members.Length ||
            !ctor.GetParameters().Zip(members).All(pair =>
                string.Equals(pair.First.Name, pair.Second, StringComparison.OrdinalIgnoreCase) &&
                type.GetProperty(pair.Second)?.PropertyType == pair.First.ParameterType &&
                fields.Any(f => f.IsInitOnly && f.Name == $"<{pair.Second}>k__BackingField" &&
                    f.FieldType == pair.First.ParameterType)))
            throw new NotSupportedException($"Supply an explicit factory for {type.Name}.");
    }

    internal EditSession<Order, EditRows<int, Line, Cells>> Begin(Order original)
    {
        EditRows<int, Line, Cells> Rows(EditScope<Order> root) =>
            root.Rows<int, Line, Cells>(0, nameof(Order.Parcels), root.Original.Parcels, x => x.Id,
                row => new(row, element), row =>
                {
                    if (!row.HasChanges) return row.Original;
                    var cells = new Cells(row, element);
                    return new Line(row.Original.Id, cells.Price.Value, cells.Quantity.Value);
                });
        return new(Schema, Schema, original, Rows, root => root.HasChanges
            ? replace(root.Original, [.. Rows(root).Build()]) : root.Original);
    }

    internal sealed class Cells(EditScope<Line> row, StructureSchema<Line> schema)
    {
        internal EditField<decimal> Price => row.Field(1, nameof(Line.Price), row.Original.Price);
        internal EditField<int> Quantity => row.Field(2, nameof(Line.Quantity), row.Original.Quantity);

        internal EditField<T> Get<T>(string member)
        {
            _ = schema.GetField<T>(member);
            object field = member switch
            {
                nameof(Line.Price) => Price,
                nameof(Line.Quantity) => Quantity,
                _ => throw new ArgumentException("Read-only member.", nameof(member))
            };
            return (EditField<T>)field;
        }
    }
}
