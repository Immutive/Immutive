using System.Collections.Immutable;
using static Guard;

internal static class Checks
{
    public static void Compatibility(Record packet, Expect expected)
    {
        int rejected = 0;
        void Reject(Record p, Expect e)
        {
            try { _ = new Plan(p, e, ReviewDerived.Revised); }
            catch (InvalidDataException) { rejected++; return; }
            throw new InvalidOperationException("Unverified transfer");
        }
        var scope = expected.Source;
        foreach (var other in new[] {
            scope with { Dataset = "unrelated" }, scope with { Revision = "v18" },
            scope with { Units = "USD" }, scope with { Comparison = "UInt32" },
            scope with { Dependencies = "closed-bcl/2" }
        }) Reject(packet, expected with { Source = other });
        foreach (var incomplete in new[] { scope with { Dependencies = "unknown" }, scope with { Units = "" } })
            Reject(packet with { Source = incomplete }, expected with { Source = incomplete });
        var changed = packet.Rule with { Shape = packet.Rule.Shape.Replace("Int32", "Int64") };
        Reject(packet with { Rule = changed }, expected with { Published = changed });
        Reject(packet with { Rule = ReviewDerived.Cases.Rule }, expected);
        Reject(packet with { Format = 2 }, expected);
        Reject(packet with { Length = 7 }, expected);
        Reject(packet with { PageSize = 0 }, expected);
        Reject(packet with { Groups = [] }, expected);
        Reject(packet with { Groups = [new int[8], .. packet.Groups.Skip(1)] }, expected);
        Reject(packet with { Groups = [[-1,3,0,0,0,0,0,0], .. packet.Groups.Skip(1)] }, expected);
        Reject(packet with { Slots = null }, expected);
        Reject(packet with { Slots = [.. packet.Slots!, 0] }, expected);
        Reject(packet with { Slots = [] }, expected);
        var scratch = Record.Load(packet.Bytes());
        var snapshot = new Plan(scratch, expected, ReviewDerived.Cases);
        Array.Clear(scratch.Slots!);
        foreach (var counts in scratch.Groups) Array.Clear(counts);
        // The fourth row is the only old hit. Changes to the caller's buffers
        // after validation must not redirect the lookup to the third row.
        var result = snapshot.Finish((start, length) =>
        {
            Require(start == 3 && length == 1);
            return 0;
        });
        Require(result.Reads == 1 && result.Value == 0);
        Console.WriteLine($"Compatibility: rejected {rejected} mismatches before any reads.");
    }

    public static void CrossCheck(Expect expected, Question[] questions)
    {
        var old = expected.Published;
        Oracle.Run((kind, codes) =>
        {
            var test = Record.Capture(expected.Source, old, (Detail)kind, codes.Length, 2, i => codes[i]);
            var p = new Plan(test, expected with { Length = codes.Length }, ReviewDerived.Revised);
            return (p.Min, p.Max);
        }, (y,d,f) => old.Code(new(y,d,f)));
        ReadOrder.Check();
        Positions.Check();

        var rng = new Random(384);
        int[] amounts = [int.MinValue, 9_999, 10_000, 19_999, 20_000, 49_999, 50_000, int.MaxValue];
        int[] days = [int.MinValue, 0, 1, 2, int.MaxValue];
        int passes = 0;
        for (int trial = 0; trial < 60; trial++)
        {
            int size = new[] { 1, 2, 17, 64, 256 }[trial % 5];
            var rows = Enumerable.Range(0, rng.Next(1, 513)).Select(i =>
                trial % 3 != 0 && i % 17 != 0 ? new Invoice(trial % 3 == 1 ? 0 : 20_000, 2, true) :
                new Invoice(amounts[rng.Next(amounts.Length)], days[rng.Next(days.Length)], rng.Next(2) == 1))
                .ToImmutableArray();
            foreach (var detail in Enum.GetValues<Detail>())
            {
                var record = Record.Capture(expected.Source, old, detail, rows.Length, size, i => old.Code(rows[i]));
                if (detail is Detail.Indexed or Detail.Pages)
                    Require(Packed.Read(Packed.Write(record)).Bytes().SequenceEqual(record.Bytes()));
                foreach (var question in questions)
                {
                    var plan = new Plan(record, expected with { Length = rows.Length }, question.Query);
                    int actual = question.Full(rows);
                    foreach (bool widest in new[]{false,true})
                    {
                        var seen = new HashSet<int>();
                        var result = plan.Finish((start, n) =>
                        {
                            for (int i = start; i < start + n; i++) Require(seen.Add(i));
                            return question.Count(rows, start, n);
                        }, widest);
                        Require(result.Reads == seen.Count && result.Value == actual);
                        if (detail == Detail.Indexed && size <= 17 && question.Query.Threshold == null)
                            Require(result.Reads == plan.Max - plan.Min);
                        passes++;
                    }
                }
            }
        }
        Console.WriteLine($"Full C# vs. transfer: {passes} seeded comparisons, both read orders.");
    }
}
