#if COUNT_CALLS
using BusinessDataManagement;
using ConfigurationEditor;
using Factories;

namespace P4a;

internal static class Counts
{
    internal static void Capture(TextWriter csv, string name, Mode mode, object? before, Func<object?> work)
    {
        PoolCount.Roots = BookCount.Roots = Wide.Checks = 0;
        PoolCount.Rules = StockCount.Rules = PlanCount.Rules = Depth.Calls = 0;
        var after = work();
        int roots = PoolCount.Roots + BookCount.Roots + Wide.Checks;
        int rules = PoolCount.Rules + StockCount.Rules + PlanCount.Rules + Depth.Calls;
        // Each Budget factory runs two integer rules. Each other probed factory
        // has one instrumented rule whose parameters are present in these inputs.
        int factories = rules - PoolCount.Rules / 2;
        int? fresh = null, unchanged = null, shared = null;
        void Rows<T>(IEnumerable<T> oldRows, IEnumerable<T> newRows, int parents) where T : class
        {
            var pairs = oldRows.Zip(newRows).ToArray();
            unchanged = pairs.Count(p => p.First.Equals(p.Second));
            shared = pairs.Count(p => ReferenceEquals(p.First,p.Second));
            fresh = parents + pairs.Length - shared;
        }
        switch (before,after)
        {
            case (Settings a, Settings b):
                Rows(a.Queues,b.Queues,Convert.ToInt32(!ReferenceEquals(a,b)) + Convert.ToInt32(!ReferenceEquals(a.Pool,b.Pool)));
                break;
            case (Book a, Book b):
                Rows(a.Orders[1].Lines,b.Orders[1].Lines,Convert.ToInt32(!ReferenceEquals(a,b)) +
                    Convert.ToInt32(!ReferenceEquals(a.Orders[1],b.Orders[1])));
                break;
            case (Sheet a, Sheet b): Rows(a.Rows,b.Rows,Convert.ToInt32(!ReferenceEquals(a,b))); break;
            case (DeliveryPlan a, DeliveryPlan b):
                unchanged = 1;
                shared = Convert.ToInt32(ReferenceEquals(a.Shipment,b.Shipment));
                fresh = Convert.ToInt32(!ReferenceEquals(a,b)) + Convert.ToInt32(!ReferenceEquals(a.Window,b.Window)) + 1-shared;
                break;
            case (_, null): break;
            default: fresh = factories; break;
        }
        csv.WriteLine($"{name},{mode},{roots},{factories},{rules},{fresh},{unchanged},{shared}");
    }
}
#endif
