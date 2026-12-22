using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;
using OrderExample;

namespace Playground.Core;

public enum Scope { ByKey, All, EntireOrder, Filtered }

public sealed record Picker(Scope Scope = Scope.ByKey, int Key = 7, bool Shipping = true, bool UnitPrice = true,
    bool Quantity = false, bool Subtotal = true, decimal Minimum = 100m)
{
    public bool HasLines => UnitPrice || Quantity || Subtotal;
    public bool IsValid => Scope == Scope.EntireOrder || Shipping || HasLines;
    public bool CanSave => IsValid && Scope is Scope.ByKey or Scope.All;

    internal (StructureSchema<Order> Schema, string Code) Build()
    {
        const string compare = "var comparison = selected.Compare(before, after);";
        if (Scope == Scope.EntireOrder)
            return (Order.StructureSchema, "var selected = Order.StructureSchema;\n" + compare);
        if (!IsValid) throw new InvalidOperationException("Select at least one field.");

        var fields = Order.StructureFields;
        var selected = new List<StructureSelection<Order>>();
        var expressions = new List<string>();
        // Capture the exact field expressions that run, including computed properties.
        // 小計など、実際に選択する式をそのまま画面にも載せる。
        void Add(StructureSelection<Order> field, [CallerArgumentExpression(nameof(field))] string expression = "")
        {
            selected.Add(field);
            expressions.Add(expression);
        }

        var code = "var fields = Order.StructureFields;\n";
        if (Shipping) Add(fields.Shipping.Cost);
        if (HasLines)
        {
            var lines = fields.Lines;
            var line = Scope switch
            {
                Scope.ByKey => lines.ByKey(Key),
                Scope.All => lines.All(),
                Scope.Filtered => lines.Where(lines.UnitPrice, price => price >= Minimum),
                _ => throw new ArgumentOutOfRangeException(nameof(Scope))
            };
            if (UnitPrice) Add(line.UnitPrice);
            if (Quantity) Add(line.Quantity);
            if (Subtotal) Add(line.Subtotal);
            code += "var lines = fields.Lines;\n" + (Scope switch
            {
                Scope.ByKey => FormattableString.Invariant($"var line = lines.ByKey({Key});\n"),
                Scope.All => "var line = lines.All();\n",
                _ => FormattableString.Invariant($"var line = lines.Where(lines.UnitPrice, price => price >= {Minimum}m);\n")
            });
        }

        code += $"var selected = Order.StructureSchema.Select(\n    {string.Join(", ", expressions)});\n" + compare;
        return (Order.StructureSchema.Select([.. selected]), code);
    }

    internal static Picker From(StructureSchema<Order> restored)
    {
        // A valid library selection may mix keys. The picker has only one line selector.
        // ライブラリで有効な選択でも、画面の一つの明細指定で表せるか確認する。
        var fields = restored.ExportSelection().Fields;
        var selector = fields.SelectMany(field => field.Elements).FirstOrDefault();
        var scope = selector?.Kind == StructureSelectionKind.All ? Scope.All : Scope.ByKey;
        int key = selector?.Key is { } saved
            ? int.Parse(saved.Payload, CultureInfo.InvariantCulture) : 7;
        bool Contains(string name) => fields.Any(field =>
            restored.TryGetField(field.SchemaId, field.FieldId, out var info) && info.MemberId == name);
        var picker = new Picker(scope, key, Contains(nameof(ShippingOptions.Cost)), Contains(nameof(Line.UnitPrice)),
            Contains(nameof(Line.Quantity)), Contains(nameof(Line.Subtotal)));
        if (!picker.IsValid || picker.Build().Schema.SaveSelection() != restored.SaveSelection())
            throw new ArgumentException("This selection cannot be represented by the order picker.", nameof(restored));
        return picker;
    }
}
