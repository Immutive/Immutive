using static BillsIndex;
using static Checks;
using static Measure;

internal static class EvidenceMeasure
{
    public static void Run()
    {
        Console.WriteLine($".NET {Environment.Version}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}. " +
            "Times and thread allocations per operation, median of five batches after warmup.");
        var ids = DecisionCases.Facts.Select(f => f.Id).ToArray();
        var signatures = Rules.Signatures;
        var pairs = (from i in Enumerable.Range(0, 4)
                     from j in Enumerable.Range(0, i)
                     select (i, j, range: new Bounds(signatures, ids[i], ids[j], Joint.Id))).ToArray();
        bool? ByPairs(int[] values)
        {
            foreach (var p in pairs)
            {
                var (min, max) = p.range.Range(4, values[p.i], values[p.j]);
                if (min >= 1) return true;
                if (max < 1) return false;
            }
            return null;
        }

        var table = new Evidence(signatures, ids, Joint.Id, 4, 1, allowBox: false);
        var box = new Evidence(signatures, ids, Joint.Id, 4, 1);
        Require(box.Route == "subset + conjunction");
        int total = 0, paired = 0, together = 0;
        for (int u = 0; u <= 4; u++)
            for (int a = u; a <= 4; a++)
                for (int b = u; b <= 4; b++)
                    for (int c = u; c <= 4; c++)
                    {
                        int[] values = [a, b, c, u];
                        total++;
                        bool? two = ByPairs(values);
                        var p = box.Explain(values);
                        var generic = table.Explain(values);
                        Require(two == null || p.Yes == two);
                        Require(p.Min == generic.Min && p.Max == generic.Max &&
                            p.Reasons.SequenceEqual(generic.Reasons) && p.Changes.SequenceEqual(generic.Changes));
                        Require((two != null) == (p.MinimumSize is >= 0 and <= 2));
                        if (two != null) paired++;
                        if (p.Yes != null) together++;
                    }
        Console.WriteLine($"N=4: pairs {paired}/{total}, joint {together}/{total}. " +
            $"Table {table.Entries} projections. Analytic {1 << ids.Length} representative slots.");
        int[] test = [3, 3, 3, 0];
        Time("Prepare 6 pairs", 1000, () =>
        {
            var result = new Bounds[pairs.Length];
            for (int i = 0; i < pairs.Length; i++)
                result[i] = new Bounds(signatures, ids[pairs[i].i], ids[pairs[i].j], Joint.Id);
            GC.KeepAlive(result);
            return result.Length;
        });
        Time("Prepare finite table", 100, () => new Evidence(signatures, ids, Joint.Id, 4, 1, allowBox: false).Entries);
        Time("Prepare analytic", 1000, () => new Evidence(signatures, ids, Joint.Id, 4, 1).All);
        Time("Try all 6 pairs (unknown)", 20000, () => ByPairs(test) == null ? 0 : 1);
        Time("Finite table verdict", 20000, () => table.Decide(test, 15) == true ? 1 : 0);
        Time("Analytic verdict", 20000, () => box.Decide(test, 15) == true ? 1 : 0);
        Time("Finite table reasons + changes", 5000, () => table.Explain(test).Changes.Length);
        Time("Analytic reasons + changes", 5000, () => box.Explain(test).Changes.Length);

        // Compare the price of the guards on identical input: two explanations,
        // the shortest invalidated and the longer one untouched.
        var plan = new Plan<Bill>(Rules, DecisionCases.Facts, []);
        var original = plan.Capture(DecisionCases.Initial);
        var q = plan.Observe(Joint, 1, 4, DecisionCases.Facts);
        var old = q.Explain(original.Detach());
        var fresh = original.Set(0, original[0] with { Yen = 20_000 }).Detach();
        int diff = Plan<Bill>.Observation.Proof.Difference(old.Counts, q.Explain(fresh).Counts);
        Time("One guard, changed mask given", 50000, () => (old.Reasons[0] & diff) == 0 ? 1 : 0);
        Time("All guards, changed mask given", 50000, () => old.MayChange(diff) ? 0 : 1);
        Time("Recheck from summary", 10000, () => (int)old.Check(fresh));

        const int n = 1_000_000;
        var data = new Bill[n];
        Bill[] pattern = [new(5_000, 1, false, true), new(20_000, 0, false, true), new(20_000, 1, false, false)];
        for (int i = 0; i < n - 1; i++) data[i] = pattern[i % 3];
        data[^1] = new(20_000, 1, false, true);
        var full = new Plan<Bill>(Rules, [.. DecisionCases.Facts, Joint], []);
        var source = plan.Capture(data);
        var all = full.Capture(data);
        var ask = plan.Observe(Joint, 1, n, DecisionCases.Facts);
        var before = ask.Explain(source.Detach());
        var w = ask.Track(source);
        var edit = data[1] with { Review = false };
        var revised = source.Set(1, edit);
        var touched = w.Set(1, edit);
        var exact = all.Set(1, edit);
        Require(before.Yes == true && before.Min == 1 && before.Check(revised.Detach()) == Review.NeedRows);
        Require(touched.Yes == true && touched.Seen == 1 && touched.Min == 1 && exact.Count(Joint) == 1);
        Require(w.Set(n - 1, data[^1] with { Review = false }).Yes == null);
        Console.WriteLine($"N={n}, counters {source.Payload}/{all.Payload} B. " +
            $"Bounds after nonmatch edit [{ask.Explain(revised.Detach()).Min},{ask.Explain(revised.Detach()).Max}] " +
            $"vs [{touched.Min},{touched.Max}] with one observed row.");
        Time("Capture four counts + input", 1, () => plan.Capture(data).Count(Large)!.Value);
        Time("Capture five counts + input", 1, () => full.Capture(data).Count(Joint)!.Value);
        Time("Explain N=1M", 10000, () => ask.Explain(source.Detach()).Min);
        Time("Edit + summary only (unknown)", 5000, () => (int)before.Check(source.Set(1, edit).Detach()));
        Time("Edit + tracking (true)", 5000, () => w.Set(1, edit).Min);
        Time("Edit + pre-counted target (true)", 5000, () => all.Set(1, edit).Count(Joint)!.Value);
        var many = w;
        for (int i = 0; i < 1024; i++) many = many.Inspect(i);
        Require(many.Seen == 1024 && many.Inspect(0) == many);
        Time("Tracking: repeat same position", 10000, () => many.Inspect(0).Seen);
        Time("Tracking: 1025th distinct position", 10000, () => many.Inspect(1024).Seen);
        data[1] = edit;
        Time("Contiguous manual Any (last hit)", 5, () =>
        {
            foreach (var row in data) if (Bills.Joint(row)) return 1;
            return 0;
        });
    }
}
