// Input: Unit price | 単価
// Try: Show this price twice with different precision. Check how often the price getter runs. | 同じ単価を異なる小数桁数で表示し、単価の取得回数を確認します。
using System.Globalization;
using Immutive.StructuralView;

namespace Scenarios.Case34;

public static class Example
{
    public static string Run(int input)
    {
        int reads = 0;
        var schema = StructureSchema.Define<decimal>("item", b =>
            b.Scalar("Price", price => { reads++; return price; }));
        var tree = schema.Read(input);

        string Show(string format)
        {
            var style = new StructureStyle { Culture = CultureInfo.InvariantCulture, NumberFormat = format };
            var price = tree.ForDisplay(style).Values.Single();
            return $"{price.Name} = {price.Text}   (reads = {reads})";
        }

        var invoice = Show("F2");
        var summary = Show("F0");
        if (reads != 1) throw new InvalidOperationException("Expected one price read.");
        return $"Invoice   {invoice}\nSummary   {summary}";
    }
}
