using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Group = Immutive.StateMachines.Recovery.IndependentGroup<int, int, int>;
using static Immutive.StateMachines.Decision;

var stock = new Dictionary<string, int> { ["East"] = 8, ["West"] = 5 };
var release = new Operation<int, int, int>(
    new(0, (s, qty) => qty > 0
        ? Accept(s - qty, qty)
        : Reject("Positive quantity required"), s => s >= 0),
    "release/v1");
var warehouse = new Warehouse();
var demo = Directory.CreateTempSubdirectory();
var data = Path.Join(demo.FullName, "stock.db");
var witness = Path.Join(demo.FullName, "protected.db");
try
{
    using (var group = Group.Create(data, witness, stock, release, warehouse))
    {
        var first = group.Execute(new("East", "order-17", 0, 3), new("West", "order-17", 0, 2));
        Console.WriteLine($"East {first[0].Status}, West {first[1].Status}");
    }

    using (var group = Group.Open(data, witness, stock, release, warehouse))
    {
        var next = group.Execute(new("East", "order-18", 1, 1), new("West", "order-18", 0, 1));
        Console.WriteLine($"East {next[0].Status}, West {next[1].Status}");
        var west = group.For("West");
        Console.WriteLine($"West {west.Resume("order-17").Status}");
        if (group.Pending("West") is { } plan &&
            warehouse.Shipped.TryGetValue(plan.Key, out var shipment) && shipment.Units == plan.Effect)
        {
            var result = west.Resolve(new(plan.Key, plan.Version, Resolution.Applied, shipment.Receipt));
            Console.WriteLine($"West {result.Status}, units={result.State}, calls={warehouse.Calls}");
        }
    }
}
finally { demo.Delete(recursive: true); } // Only the demo discards its files.

sealed class Warehouse : IReceiver<int>
{
    public ReceiverContract Contract => new(ReplaySafety.None);
    public int Calls { get; private set; }
    public Dictionary<RequestKey, (int Units, string Receipt)> Shipped { get; } = [];

    public EffectOutcome Apply(RequestKey key, int units, CancellationToken token)
    {
        Shipped.Add(key, (units, $"shipment-{++Calls}"));
        return key.ResourceId == "West" ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }
}
