using Basics;
using Immutive.StructuralView;

namespace Checkout;

internal static class Exercises
{
    internal static void Run()
    {
        var (before, after) = Basic.Inputs(keepB: false);
        // <snippet lookup>
        var schema = Data.StructureSchema;
        var items = Data.StructureFields.Items;
        var xA = items.ByKey("A").Position.X;
        var selected = schema.Select(xA);
        var current = selected.Read(before).Values.Single();
        // </snippet>
        Check(current is { Status: StructureValueStatus.Present, Value: 10 });

        // <snippet reversePoints>
        var reversed = before with
        {
            Items = [.. before.Items.Reverse()]
        };
        var moved = selected.Read(reversed).Values.Single();
        // </snippet>
        Check(before.Items[0].Id == "A" && reversed.Items[1].Id == "A");
        Check(moved is { Status: StructureValueStatus.Present, Value: 10 });

        // <snippet allPoints>
        var allX = schema.Select(items.All().Position.X);
        var coordinates = allX.Read(before).Values.ToArray();
        // </snippet>
        Check(coordinates is [
            { SelectionIndex: 0, Value: 10 },
            { SelectionIndex: 0, Value: 20 }
        ]);

        // Path ends at the collection for a missing key. Keep the original selection.
        // 欠損時は一覧までしかたどれないため、要求した項目を残します。
        // <snippet missing>
        var xC = items.ByKey("C").Position.X;
        var requested = schema.Select(xC, xA);
        var values = requested.Read(before).Values.ToArray();
        // </snippet>
        Check(values is [
            { SelectionIndex: 0, Status: StructureValueStatus.Missing },
            { SelectionIndex: 1, Status: StructureValueStatus.Present, Value: 10 }
        ]);

        // <snippet restore>
        var saved = selected.SaveSelection();
        var restored = schema.RestoreSelection(saved);
        var again = restored.Read(before).Values.Single();
        var latest = restored.Read(after).Values.Single();
        // </snippet>
        Check(again.Value is 10 && again.Path.Equals(current.Path));
        Check(latest.Value is 15 && latest.Path.Equals(current.Path));

#if EDITING
        // <snippet validate>
        var imported = new Service("checkout", [
            new Route("pay", "/pay", new Policy(1000, new Retry(0)))
        ]);
        var validation = Service.StructureSchema.Validate(imported);
        // </snippet>
        Check(!validation.IsValid && validation.Issues.Count() == 1);
#endif

        // An external type with no attributes. The app owns the meaning of each ID.
        // 属性のない外部型です。各 ID の意味はアプリで決めます。
        // <snippet compute>
        var quota = StructureSchema.Define<(int Limit, int Used)>("quota", b =>
        {
            b.Scalar("limit", q => q.Limit);
            b.Scalar("used", q => q.Used);
        });
        var dashboard = quota.Extend(b =>
            b.Scalar("remaining", q => q.Limit - q.Used));
        var balance = dashboard.GetField<int>("remaining");
        var change = dashboard.Select(balance)
            .Compare((100, 60), (100, 85)).Changes.Single();
        // </snippet>
        Check(change.Before?.Value is 40 && change.After?.Value is 15);
        Check(quota.Read((100, 85)).Values.Count() == 2);
    }

    private static void Check(bool passed)
    {
        if (!passed) throw new InvalidOperationException("Unexpected guide result.");
    }
}
