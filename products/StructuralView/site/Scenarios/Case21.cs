// Input: Quoted price | 見積単価
// Try: Give a price and its replacement text the same appearance. Compare both with a pending price and an error. | 金額と代替文字を同じ見た目にします。単価を変え、価格未着やエラーを含む 4 つの状態を比べてください。
using System.Globalization;
using Immutive.StructuralView;

namespace Scenarios.Case21;

internal enum State { Amount, Text, Unavailable, Error }
internal sealed record Rate(State State, decimal Amount = 0, string? Message = null);

[GenerateStructureSchema("quotes")]
internal sealed record Quote([property: StructureSchemaScalar] Rate Price);

public static class Example
{
    public static string Run(int input)
    {
        var price = Quote.StructureFields.Price;
        var schema = Quote.StructureSchema
            .WithVariant(price, rate => (rate.State == State.Amount, rate.Amount))
            .WithVariantFormat<Rate, decimal>(price,
                (amount, culture) => amount.ToString("F2", culture), (other, _) => other.Message);

        var style = new StructureStyle { Culture = CultureInfo.InvariantCulture };
        Rate[] rates = [new(State.Amount, input),
            new(State.Text, Message: input.ToString("F2", style.Culture)),
            new(State.Unavailable, Message: "Pending"), new(State.Error, Message: "Import failed")];

        // Formatting preserves the original Rate, so a change of state is still visible to Compare.
        // 表示用に書式を設定しても Rate が残り、Compare で状態の変化を検出できます。
        var results = rates.Select(rate => schema.Read(new Quote(rate))).ToArray();
        var rows = results.Select(tree => tree.ForDisplay(style).Values.Single().Text).ToArray();
        var change = schema.Compare(new(rates[0]), new(rates[1])).Changes.Single();
        if (!ReferenceEquals(results[0].Values.Single().Value, rates[0]) ||
            rows[0] != rows[1] || change.Kind != StructureChangeKind.Modified)
            throw new InvalidOperationException("A number and its replacement text are different values.");

        return string.Join("\n", rates.Select((rate, i) => $"{rate.State} → {rows[i]}")) +
            $"\nAmount → Text = {change.Kind}";
    }
}
