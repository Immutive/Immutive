using System.Text.Json;
using static Checks;

internal static class Demo
{
    public static void Write(string file)
    {
        int[][] orders = Trace(OrdersIndex.Large, OrdersIndex.Late, OrdersIndex.Both, OrdersIndex.Either,
            (a, b) => new Order(a ? 12_000 : 5_000, b ? 2 : 0, false), Orders.Both);
        int[][] plant = Trace(PlantIndex.Hot, PlantIndex.Pressure, PlantIndex.Stop, PlantIndex.Alarm,
            (a, b) => new Reading(a ? 90 : 45, b ? 15 : 10, false), Plant.Stop);
        for (int i = 0; i < orders.Length; i++) Require(orders[i].SequenceEqual(plant[i]), $"Route {i}: {orders[i].Zip(plant[i]).FirstOrDefault(p => p.First != p.Second)}");
        var template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Demo.html"));
        using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
        using var writer = new StreamWriter(stream);
        writer.Write(template.Replace("__TRACE__", JsonSerializer.Serialize(orders)));
        Console.WriteLine("2 models x 4096 inputs x (4 exact + 12 threshold traces). Same answers and actual read positions.");
    }

    static int[][] Trace<T>(Condition<T> a, Condition<T> b, Condition<T> both, Condition<T> either,
        Func<bool, bool, T> make, Func<T, bool> direct)
    {
        var schema = a.Owner;
        Plan<T>[] plans = [
            new(schema,[a,b],[]),
            new(schema,[a,b],[b],trackGroups:true),
            new(schema,[a,b,either],[])];
        var probes = plans.Select(p => p.Prepare(both)).ToArray();
        var limits = plans.Take(2).Select(p => p.Compare(both, a, b)).ToArray();
        var positions = new Plan<T>(schema, [], [a, b]);
        var query = positions.Derive(both);
        Require(query.Method == Route.Index);
        // Four counts (6 read flags, 3 count bits), followed by 2 x 6 threshold
        // decisions (6 read flags, 3 upper-bound bits, 3 lower-bound bits).
        var output = Enumerable.Range(0, 16).Select(_ => new int[4096]).ToArray();
        for (int mask = 0; mask < 4096; mask++)
        {
            var rows = Enumerable.Range(0, 6)
                .Select(i => make((mask & (1 << i)) != 0, (mask & (64 << i)) != 0)).ToArray();
            int expected = rows.Count(direct);
            for (int k = 0; k < probes.Length; k++)
            {
                int reads = 0;
                var snapshot = plans[k].Capture(rows);
                var answer = snapshot.Ask(probes[k], i => reads |= 1 << i);
                Require(answer.Count == expected && answer.RowsRead == int.PopCount(reads));
                output[k][mask] = (reads << 3) | answer.Count;
                if (k >= limits.Length) continue;
                for (int cutoff = 1; cutoff <= 6; cutoff++)
                {
                    reads = 0;
                    var d = snapshot.AtLeast(limits[k], cutoff, i => reads |= 1 << i);
                    Require(d.Yes == (expected >= cutoff) && d.RowsRead == int.PopCount(reads));
                    Require(d.Min <= expected && expected <= d.Max && (d.Yes ? d.Min >= cutoff : d.Max < cutoff));
                    output[4 + 6 * k + cutoff - 1][mask] = (reads << 6) | (d.Max << 3) | d.Min;
                }
            }
            int count = query.Read(positions.Capture(rows).Detach())!.Value;
            Require(count == expected);
            output[3][mask] = count;
        }
        return output;
    }
}
