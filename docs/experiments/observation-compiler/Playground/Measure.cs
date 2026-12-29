using System.Diagnostics;
using static OrdersIndex;
using static Checks;

internal static class Measure
{
    static long checksum;

    internal static void Time(string label, int n, Func<long> test)
    {
        long Batch()
        {
            long sum = 0;
            for (int i = 0; i < n; i++) sum += test();
            return sum;
        }
        long expected = Batch();
        var samples = new (double Ns, double Bytes)[5];
        for (int k = 0; k < samples.Length; k++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long stamp = Stopwatch.GetTimestamp();
            long answer = Batch();
            double ns = Stopwatch.GetElapsedTime(stamp).TotalNanoseconds;
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Require(answer == expected);
            samples[k] = (ns / n, (double)allocated / n);
            checksum ^= answer;
        }
        var middle = samples.OrderBy(x => x.Ns).ElementAt(2);
        Console.WriteLine($"{label,-40}{middle.Ns,13:0.0} ns {middle.Bytes,12:0.0} B x{n}");
    }

    public static void Run()
    {
        Console.WriteLine($".NET {Environment.Version}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}. 5 batches after warmup, median time + same-batch allocation per operation.");
        var all = Enumerable.Range(0, Rules.Names.Length).Select(i => Rules[i]).ToArray();
        var simple = new Plan<Order>(Rules, all, []);
        var shared = new Plan<Order>(Rules, all, all);
        var separate = new Plan<Order>(Rules, all, all, share: false);
        Console.WriteLine($"Order: {all.Length} count predicates -> {simple.Counts.Keys.Length} counters + N, {shared.Positions!.Classes} projected classes.");
        const int n = 1_000_000;
        var data = Enumerable.Range(0, n).Select(i => new Order(i % 2 == 0 ? 100 : 20_000, i == 63 || i == n - 1 ? 1 : 0, false)).ToArray();
        var replacement = data[63] with { Paid = true };
        int[] VisitAll()
        {
            int[] result = new int[all.Length];
            foreach (var d in data)
            {
                int s = Rules.Classify(d);
                for (int j = 0; j < result.Length; j++) result[j] += (s >> j) & 1;
            }
            return result;
        }
        var flat = VisitAll();
        var check = simple.Capture(data);
        foreach (var condition in all) Require(flat[condition.Id] == check.Count(condition));
        Time("plan 10 counts", 300, () => new Plan<Order>(Rules, all, []).Counts.Keys.Length);
        Time("10 counters only, no input copy", 2, () => VisitAll()[Both.Id]);
        Time("10 counters read all", 50000, () => flat.Sum());
        Time("basis read all", 5000, () => { int sum = 0; foreach (var c in all) sum += check.Count(c)!.Value; return sum; });
        foreach (var (name, plan) in new[] { ("counts", simple), ("planes", separate), ("shared", shared) })
        {
            var before = plan.Capture(data);
            var after = before.Set(63, replacement);
            Console.WriteLine($"{name}: payload={before.Payload} B, bits/row={plan.Positions?.BitsPerRow ?? 0}");
            Require(before.Count(Both) == 2 && after.Count(Both) == 1);
            Time(name + " build inc. input copy", 1, () => plan.Capture(data).Count(Both)!.Value);
            Time(name + " edit/old version retained", 5000, () => before.Set(63, replacement).Count(Both)!.Value);
            Time(name + " irrelevant edit", 5000, () => before.Set(63, data[63] with { Yen = 20001 }).Count(Both)!.Value);
            if (plan.Positions != null)
            {
                Require(before.First(Both) == 63 && after.First(Both) == n - 1);
                Time(name + " first (last row)", 50000, () => after.First(Both));
            }
        }

        foreach (var plan in new[]{
            new Plan<Order>(Rules,[Large,Late,One],[]),
            new Plan<Order>(Rules,[],[Large,Late]),
            new Plan<Order>(Rules,[Large,Either],[Late]),
            new Plan<Order>(Rules,[Large,Late],[VeryLarge])})
        {
            var evidence = plan.Capture(data).Detach();
            var query = plan.Derive(Both);
            int? answer = query.Read(evidence);
            Require(query.Method == Route.Insufficient ? answer == null : answer == 2);
            Time(query.Method + " prepare", 100, () => (int)plan.Derive(Both).Method);
            Time(query.Method + " detached read", query.Method is Route.Both or Route.Index ? 20 : 10000, () => query.Read(evidence) ?? -1);
        }

        var lookup = new Plan<Order>(Rules, [Large, Late], [Late], trackGroups: true);
        var probe = lookup.Prepare(Both);
        var decision = lookup.Compare(Both, Large, Late);
        var plain = new Plan<Order>(Rules, [Large, Late], []);
        var plainDecision = plain.Compare(Both, Large, Late);
        Time("probe prepare", 200, () => lookup.Prepare(Both).Alternatives);
        Time("probe capture inc. input copy", 1, () => lookup.Capture(data).Payload);

        foreach (int late in new[] { 0, 2, 10_000, 500_000, 999_998, 1_000_000 })
        {
            for (int i = 0; i < n; i++)
            {
                bool overdue = (i * 48271L) % n < late;
                data[i] = new Order(i % 3 == 0 ? 12345 : 3000, overdue ? 1 : 0, false);
            }
            var snapshot = lookup.Capture(data);
            var result = snapshot.Ask(probe);
            int expected = 0;
            foreach (var d in data) if (Orders.Both(d)) expected++;
            Require(result.Count == expected && result.RowsRead == Math.Min(late, n - late));
            Console.WriteLine($"Late={late}, both={result.Count}, source rows={result.RowsRead}, index nodes={result.NodesVisited}, payload={snapshot.Payload} B");
            Time("select + read", result.RowsRead < 10 ? 10000 : 2, () => snapshot.Ask(probe).Count);
            Time("manual scan contiguous", 5, () =>
            {
                int found = 0;
                foreach (var d in data) if (Orders.Both(d)) found++;
                return found;
            });
            if (late is 2 or 999_998)
            {
                var noIndex = plain.Capture(data);
                var (lo, hi) = decision.Range(snapshot.Detach());
                Require(plainDecision.Range(noIndex.Detach()) == (lo, hi));
                Console.WriteLine($"Possible range [{lo},{hi}], no-index payload={noIndex.Payload} B");
                Time("bounds only, no index", 10000, () => plainDecision.Range(noIndex.Detach()).Min);
                foreach (int k in new[] { late == 2 ? 3 : 300_000, lo + 1, hi })
                {
                    var test = snapshot.AtLeast(decision, k);
                    Require(test.Yes == (expected >= k) && noIndex.AtLeast(plainDecision, k).Yes == test.Yes);
                    Console.WriteLine($"At least {k}? {test.Yes}, now [{test.Min},{test.Max}], rows={test.RowsRead}, nodes={test.NodesVisited}");
                    Time("decision", 10000, () => snapshot.AtLeast(decision, k).RowsRead);
                }
            }
        }
        Console.WriteLine($"checksum {checksum}");
    }
}
