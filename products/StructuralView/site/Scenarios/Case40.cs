// Input: New unit price | 新しい単価
// Try: Change the shipping address and the unit price on line 7. Check that the original address and shared billing address stay intact. | 配送先と明細 7 の単価を変えます。元の住所と、改訂後も共有する請求先がそのまま残ることを確認します。
using System.Collections.Immutable;
using Immutive.StructuralView;

namespace Scenarios.Case40;

internal sealed record Address(string City);
internal sealed record Line([property: StructureSchemaKey] int Id, int Price);

[GenerateStructureSchema("order")]
internal sealed record Order(Address Shipping, Address Billing, ImmutableArray<Line> Lines);

public static class Example
{
    public static string Run(int input)
    {
        var address = new Address("Kyoto");
        var original = new Order(address, address, [new(7, 100), new(8, 20)]);
        var schema = Order.StructureSchema;
        var before = schema.Read(original);

        // Replace only the changed branches. Billing and line 8 remain shared.
        // 変更した枝だけを差し替え、請求先と明細 8 は共有します。
        var updated = original with
        {
            Shipping = address with { City = "Nara" },
            Lines = original.Lines.SetItem(0, original.Lines[0] with { Price = input })
        };
        var comparison = schema.CompareTrees(before, schema.Read(updated));
        var changes = comparison.Changes.Select(c => $"{c.Path}   {c.Before!.Value} → {c.After!.Value}");
        return $"Billing   {original.Billing.City} → {updated.Billing.City}\n" + string.Join("\n", changes);
    }
}
