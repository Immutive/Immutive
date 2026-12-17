// Input: Revised quantity | 変更後の数量
// Try: Enter 10 to skip saving. Any other quantity changes the selected field. | 10 なら保存を見送ります。別の数量にすると保存対象になります。
using Immutive.StructuralView;

namespace Scenarios.Case03;

[GenerateStructureSchema("draft")]
internal sealed record Draft(int Quantity, string Note);

public static class Example
{
    public static string Run(int input)
    {
        var saved = new Draft(10, "original");
        var draft = new Draft(input, "edited");
        var selected = Draft.StructureSchema.Select(Draft.StructureFields.Quantity);
        var result = selected.Compare(saved, draft);

        // A note edit alone should never trigger a quantity update.
        // メモの変更だけでは数量を更新しない。
        bool save = result.HasChanges;
        if (save != result.Changes.Any() || save != (input != saved.Quantity))
            throw new InvalidOperationException("Unexpected save decision.");
        return $"Quantity = {saved.Quantity} → {draft.Quantity}   HasChanges = {save}   {(save ? "Save" : "Skip")}";
    }
}
