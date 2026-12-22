using Scenarios.Case48;

internal static class GuideChoices
{
    internal static void Verify()
    {
        // At 20 both prices match. The selected line IDs must still differ.
        // 単価がどちらも 20 のときも、選んだ明細 ID は区別できる。
        foreach (int price in new[] { 1, 20, 50, 99 })
        {
            if (Example.Run(price) != $"ByKey(7) · ID 7 → 7 · 100 → {price}\nByIndex(0) · ID 7 → 8 · 100 → 20")
                throw new InvalidOperationException("Check the ID and unit price after the reorder.");
            if (Scenarios.Case49.Example.Run(price) != $"Unit price · 100 → {price}\n" +
                "Select · 1 change · 0 hidden\nForDisplay · 2 changes · 1 hidden")
                throw new InvalidOperationException("Only the second comparison should contain the hidden fee.");
        }

        var lines = Order.StructureFields.Lines;
        var keyed = Order.StructureSchema.WithKey(lines.Source, lines.Id, policyId: "line-id");
        var byId = keyed.GetRepeat(lines.Source);
        try
        {
            byId.ByIndex(0);
            throw new InvalidOperationException("A keyed list must reject positional selection.");
        }
        catch (ArgumentException) { }
        UseCase.Verified(48);
        UseCase.Verified(49);
    }
}
