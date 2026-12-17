using System.Collections.Immutable;
using Immutive.StructuralView;

namespace OrderRevisions;

internal sealed record Address(string City);
internal sealed record Line([property: StructureSchemaKey] int Id, decimal Price);

[GenerateStructureSchema("revision")]
internal sealed record Order(Address Shipping, Address Billing, ImmutableArray<Line> Lines);

internal static class ImmutableInputs
{
    internal static void Check()
    {
        var address = new Address("京都");
        var original = new Order(address, address, [new(7, 100), new(8, 200)]);
        var updated = original with
        {
            Shipping = address with { City = "奈良" },
            Lines = original.Lines.SetItem(0, original.Lines[0] with { Price = 150 })
        };

        var addresses = StructureSchema.Define<Address>("address", b => b.Scalar("City", a => a.City));
        var lines = StructureSchema.Define<Line>("line", b =>
        {
            b.Scalar("Id", l => l.Id);
            b.Scalar("Price", l => l.Price);
        });
        var manual = StructureSchema.Define<Order>("revision", b =>
        {
            b.Group("Shipping", o => o.Shipping, addresses);
            b.Group("Billing", o => o.Billing, addresses);
            b.Repeat("Lines", o => o.Lines, l => l.Id, lines);
        });
        foreach (var schema in new[] { Order.StructureSchema, StructureSchema.From<Order>("revision"), manual })
        {
            var before = schema.Read(original);
            var after = schema.Read(updated);
            // 同じ住所を二か所に置いても循環ではない。改訂後も請求先と明細 8 は共有する。
            // Sharing an address creates no cycle. The revision still shares the billing address and line 8.
            if (!ReferenceEquals(original.Billing, updated.Billing)
                || !ReferenceEquals(original.Lines[1], updated.Lines[1])
                || schema.Compare(original, original).HasChanges || schema.CompareTrees(before, before).HasChanges)
                throw new InvalidOperationException("同じ注文に差分があります。");

            CheckChanges(schema.Compare(original, updated));
            CheckChanges(schema.CompareTrees(before, after));
            if (before.Values.Count(v => v.Value is "京都") != 2
                || after.Values.Count(v => v.Value is "京都") != 1
                || before.Values.Single(v => v.Value is 100m).Path[1].Key is not 7)
                throw new InvalidOperationException("改訂前後で値を取り違えました。");
        }
        UseCase.Verified(40);
    }

    private static void CheckChanges(StructureComparison comparison)
    {
        var changes = comparison.Changes.ToArray();
        if (changes.Length != 2 || changes.Any(c => c.Kind != StructureChangeKind.Modified)
            || !changes.Any(c => c.Before!.Value is "京都" && c.After!.Value is "奈良")
            || !changes.Any(c => c.Before!.Value is 100m && c.After!.Value is 150m && c.After.Path[1].Key is 7))
            throw new InvalidOperationException("配送先と明細 7 の単価だけが変わるはずです。");
    }
}
