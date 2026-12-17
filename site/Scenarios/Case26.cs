// Input: Shipping fee | 送料
// Try: Set the invoice fee. A saved estimate selection should find it under Charges after the field moves. | 請求書の送料を入力してください。見積書で保存した指定で、移動後の Charges 配下の送料を取得できます。
using Immutive.StructuralView;

namespace Scenarios.Case26;

[GenerateStructureSchema("shipping")]
internal sealed record Estimate(Delivery Delivery);
internal sealed record Delivery(int Fee);

[GenerateStructureSchema("shipping")]
internal sealed record Invoice(Charges Charges);
internal sealed record Charges(int ShippingFee);

public static class Example
{
    public static string Run(int input)
    {
        const string id = "shipping-fee";
        var oldField = Estimate.StructureFields.Delivery.Fee;
        var oldSchema = Estimate.StructureSchema.WithFieldId(oldField, id);
        var definition = oldSchema.ExportStructure(t => t.Name).ToJson();
        var selection = oldSchema.Select(oldField).SaveSelection();

        // Keep the fee's ID when changing both its parent and its member name.
        // 送料の親とメンバー名を変えても、送料の ID は引き継ぎます。
        var newSchema = Invoice.StructureSchema.WithFieldId(Invoice.StructureFields.Charges.ShippingFee, id);
        var previous = StructureDefinitionSnapshot.FromJson(definition);
        var changes = previous.Compare(newSchema.ExportStructure(t => t.Name));
        var move = changes.Single(change => change.FieldId == id);
        var fee = newSchema.RestoreSelection(selection).Read(new Invoice(new Charges(input))).Values.Single();
        if (move is not { Kind: StructureDefinitionChangeKind.Modified,
            Before.ParentId: "auto:m:Delivery", After.ParentId: "auto:m:Charges" } || !Equals(fee.Value, input))
            throw new InvalidOperationException("Expected the same fee under its new parent.");

        return $"{move.FieldId} → {move.Kind}\n{move.Before.ParentId} → {move.After.ParentId}\n" +
            $"{fee.Path} = {fee.Value}";
    }
}
