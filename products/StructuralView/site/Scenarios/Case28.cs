// Input: Shipping fee | 送料
// Try: Change the fee. The public estimate hides it by default. The staff view shows it and keeps tax first. | 送料を変更してください。見積書では既定で送料を隠し、社内画面では税額を先頭に保ったまま送料も表示します。
using Immutive.StructuralView;

namespace Scenarios.Case28;

[GenerateStructureSchema("estimates")]
internal sealed record Estimate(int Amount,
    [property: StructureDisplay(Hidden = true)] int Shipping,
    [property: StructureDisplayOrder(-1)] int Tax);

public static class Example
{
    public static string Run(int input)
    {
        var estimate = Estimate.StructureSchema.Read(new Estimate(100, input, 10));

        // Reveal the fee only on the staff screen. Both screens use the same snapshot.
        // 同じ読み取り結果を使い、社内画面だけ送料を表示します。
        var standard = new StructureStyle();
        var staff = standard.WithMember(Estimate.StructureFields.Shipping, new() { Hidden = false });
        var customer = estimate.ForDisplay(standard).Values.ToArray();
        var office = estimate.ForDisplay(staff).Values.ToArray();
        if (customer is not [{ Name: "Tax" }, { Name: "Amount" }] ||
            office is not [{ Name: "Tax" }, { Name: "Amount" }, { Name: "Shipping" }] ||
            !Equals(office[^1].GetSourceNode().Value, input))
            throw new InvalidOperationException("Only the staff view should show shipping.");

        static string Show(StructureDisplayNode[] rows) =>
            string.Join(", ", rows.Select(row => $"{row.Name} {row.Text}"));
        return $"Default → {Show(customer)}\nStaff → {Show(office)}";
    }
}
