using Immutive.StructuralView;

namespace Checkout;

internal static class Exercises
{
    internal static void Run()
    {
        // <snippet lookup>
        var service = new Service("checkout", [
            new Route("pay", "/pay", new Policy(1000, new Retry(2)))
        ]);
        var schema = Service.StructureSchema;
        var routes = Service.StructureFields.Routes;
        var timeout = routes.ByKey("pay").Policy.TimeoutMs;
        var selected = schema.Select(timeout);
        var current = selected.Read(service).Values.Single();
        // </snippet>
        Check(current is { Status: StructureValueStatus.Present, Value: 1000 });

        // Path ends at the collection for a missing key. Keep the original selection.
        // 欠損時は一覧までしかたどれないため、要求した項目を残します。
        // <snippet missing>
        var requested = schema.Select(
            routes.ByKey("health").Policy.TimeoutMs, timeout);
        var values = requested.Read(service).Values.ToArray();
        // </snippet>
        Check(values is [
            { SelectionIndex: 0, Status: StructureValueStatus.Missing },
            { SelectionIndex: 1, Status: StructureValueStatus.Present, Value: 1000 }
        ]);

        // <snippet restore>
        var saved = selected.SaveSelection();
        var restored = schema.RestoreSelection(saved);
        var again = restored.Read(service).Values.Single();
        // </snippet>
        Check(again.Value is 1000 && again.Path.Equals(current.Path));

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
