// Input: Initial weight in kg | 最初の重量（kg）
// Try: Move product 7's selection to line 8. Compare a text weight with an equal-looking reading, then weigh it again after adding another line for product 7. | 商品 7 の指定を明細 8 に移します。文字列の重量と同じ表示の実測値を比べ、同じ商品を別の明細にも追加して再計量します。
using System.Globalization;
using Immutive.StructuralView;
using Weight = Immutive.StructuralView.StructureReportValue<double>;

namespace Scenarios.Case47;

[GenerateStructureSchema("packing")]
internal sealed record Order(Line[] Lines);
internal sealed record Line(int Id, int Product, Weight Kilograms);

public static class Example
{
    public static string Run(int input)
    {
        var lines = Order.StructureFields.Lines;
        var schema = Order.StructureSchema;
        var products = schema.WithKey(lines.Source, lines.Product, policyId: "product");
        var current = schema.WithKey(lines.Source, lines.Id, policyId: "line");

        string Save(StructureSchema<Order> source, int key) =>
            source.Select(source.GetRepeat(lines.Source).ByKey(key).Get(lines.Kilograms)).SaveSelection();

        // The old product number would now point to the wrong line.
        // 商品番号をそのまま明細番号にすると、別の商品を指します。
        try
        {
            current.RestoreSelection(Save(products, 7));
            throw new InvalidOperationException("Expected the old key policy to be rejected.");
        }
        catch (StructureSelectionRestoreException e) when (e.Errors is [{ SelectionIndex: 0 }]) { }

        var style = new StructureStyle { Culture = CultureInfo.InvariantCulture, NumberFormat = "F2" };
        var text = new Weight.Text(input.ToString("F2", style.Culture));
        var original = new Order([new(7, 8, new Weight.Value(1)), new(8, 7, text)]);
        var line = original.Lines.Single(x => x.Product == 7);
        var selected = current.RestoreSelection(Save(current, line.Id));
        var measured = line with { Kilograms = new Weight.Value(input) };
        var first = new Order([original.Lines[0], measured]);
        var second = new Order([new(9, 7, new Weight.Value(10)), original.Lines[0],
            measured with { Kilograms = new Weight.Value(input + 0.25) }]);

        var state = selected.Compare(original, first).ForDisplay(style).Changes.Single();
        var next = selected.Compare(first, second).ForDisplay(style).Changes.Single();
        return $"Product 7 → line {line.Id}\nText {state.Before!.Text} → Value {state.After!.Text}" +
               $"   (same display = {state.After.HasDisplayCollision})\n" +
               $"{next.Change.Path}   {next.Before!.Text} → {next.After!.Text} kg";
    }
}
