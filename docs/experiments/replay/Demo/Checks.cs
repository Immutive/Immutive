using Table = Graph<Input, Observed>;

internal static class Checks
{
    static void Require(bool success, string reason)
    {
        if (!success) throw new InvalidOperationException(reason);
    }

    static bool Same(Input[]? a, Input[]? b) => a == null ? b == null : b != null && a.SequenceEqual(b);

    // Regression cases for the known defects. The search never sees them.
    static Input[]? Expected(Lane lane) => lane switch
    {
        Lane.Inline or Lane.Delayed => null,
        Lane.IgnoreCancel => [Input.CancelAck],
        Lane.IgnoreConflict => [Input.RaceWrite],
        Lane.ForgetTicket => [Input.LoseAck, Input.Lookup],
        Lane.UseDraft => [Input.CancelAck, Input.Edit, Input.Lookup],
        Lane.DoubleRead => [Input.Save],
        _ => throw new ArgumentException()
    };

    public static void Run()
    {
        Require(Examples.Pass(Lane.Sync), "handwritten sync examples");
        var left = Study.Record(Lane.Sync);
        var compact = left.Minimize();
        Console.WriteLine($"Sync states={left.Table.Count}->{compact.Table.Count} depth={Study.Depth}");
        foreach (var lane in Enum.GetValues<Lane>().Skip(1)) CheckLane(lane, left, compact);
        Limits();
        LostInformation();
        Console.WriteLine("PASS");
    }

    static void CheckLane(Lane lane, Table left, Table compact)
    {
        var right = Study.Record(lane);
        var small = right.Minimize();
        var raw = Comparison.Compare(left, right);
        var result = Comparison.Compare(compact, small);
        long checkedSides = 0;
        var direct = Enumeration.Run(lane, Study.Inputs, Study.Depth, (side, word, length, actual) =>
        {
            var full = side == Lane.Sync ? left : right;
            var reduced = side == Lane.Sync ? compact : small;
            if (full.Replay(word, length) != actual || reduced.Replay(word, length) != actual)
                throw new InvalidOperationException($"table {side} {Study.Path(word[..length])}");
            checkedSides++;
        });

        Require(direct.Words == 16104 && direct.Valid > 0 && checkedSides == direct.Steps * 2, "coverage");
        Require(Same(direct.Difference, Expected(lane)), $"expected witness for {lane}");
        foreach (var search in new[] { raw, result })
        {
            Require(!search.Cut && Same(search.Difference, direct.Difference), $"shortest path {lane}");
            Require(Same(search.Gap, direct.Gap), $"availability {lane}");
        }
        Require(direct.LeftOnly == 0 && (lane == Lane.Inline
            ? direct.RightOnly == 0 && result.Gap == null
            : direct.RightOnly > 0 && result.Gap is [Input.CancelParked]), "one-sided wait");
        Require(result.Finding == (Expected(lane) != null ? Finding.Difference :
            lane == Lane.Inline ? Finding.MatchWithinBound : Finding.PartialDomain), "finding");
        bool hand = Examples.Pass(lane);
        Require(hand == (lane is Lane.Inline or Lane.Delayed or Lane.ForgetTicket or Lane.UseDraft), "hand coverage");
        Console.WriteLine($"{lane} words={direct.Words} valid={direct.Valid} checkedSides={checkedSides} " +
            $"leftOnly={direct.LeftOnly} rightOnly={direct.RightOnly} states={right.Table.Count}->{small.Table.Count} " +
            $"pairs={raw.Pairs}->{result.Pairs} hand={hand} {result.Finding} [{Study.Path(result.Difference)}]");

        if (result.Difference is not { } path) return;
        var sync = new Session(Lane.Sync);
        var candidate = new Session(lane);
        for (int i = 0; i < path.Length; i++)
        {
            var a = sync.Execute(path[i]);
            var b = candidate.Execute(path[i]);
            Require(a != null && b != null && (a == b) == (i < path.Length - 1), "fresh replay");
        }
        Study.Replay(lane, path);
    }

    static void Limits()
    {
        var first = new Session(Lane.Sync);
        var inline = new Session(Lane.Inline);
        var delayed = new Session(Lane.Delayed);
        var expected = first.Execute(Input.Save);
        Require(expected == inline.Execute(Input.Save) && expected == delayed.Execute(Input.Save) &&
            first.Waits == 0 && inline.Waits == 0 && delayed.Waits == 7, "unobservable waits");
        Require(first.Execute(Input.CancelParked) == null &&
            delayed.Execute(Input.CancelParked) is { Reply: "Cancelled", Events: "RentR Cancel ReturnR" },
            "only one side can cancel a parked read");

        Input[] common = Study.Inputs.Where(a => a != Input.CancelParked).ToArray();
        var sync = Study.Record(Lane.Sync, common).Minimize();
        var asyncTable = Study.Record(Lane.Delayed, common).Minimize();
        Require(Comparison.Compare(sync, asyncTable).Finding == Finding.MatchWithinBound, "common alphabet");
        var cut = Comparison.Compare(sync, Study.Record(Lane.UseDraft, common).Minimize(), 1);
        Require(cut.Finding == Finding.Incomplete && cut.Pairs == 1 && cut.Difference == null, "budget");
        Require(Comparison.Compare(asyncTable, sync).Finding == Finding.MatchWithinBound, "symmetry");
        var reversed = Comparison.Compare(Study.Record(Lane.Delayed), Study.Record(Lane.Sync));
        Require(reversed.Finding == Finding.PartialDomain && reversed.Gap is [Input.CancelParked], "left only");

        // A count or a set cannot replace the ordered trace.
        var normal = expected ?? throw new InvalidOperationException();
        var swapped = normal with { Events = normal.Events.Replace("ReturnR RentW", "RentW ReturnR") };
        static Table One(Observed output) => Comparison.Record<int, Input, Observed>(
            0, [Input.Save], 1, (_, _) => (0, output)).Minimize();
        Require(Comparison.Compare(One(swapped), One(normal)).Difference is [Input.Save], "order");
        var port = new Store();
        port.Lookup(default);
        port.Lookup(default);
        Require(port.Drain() == "Lookup(0,0,0,0) Lookup(0,0,0,0)", "record every lookup at port");
        Console.WriteLine($"normal waits=0/0/7 common={Finding.MatchWithinBound} limited={cut.Finding}");
    }

    static void LostInformation()
    {
        var sync = Study.Record(Lane.Sync).Minimize();
        var broken = Study.Record(Lane.ForgetTicket).Minimize();
        Require(!NaiveFindsDifference(sync, broken), "screen-only shortcut should miss the bug");
        Require(Comparison.Compare(Study.Record(Lane.Sync, trace: false).Minimize(),
            Study.Record(Lane.DoubleRead, trace: false).Minimize()).Difference == null, "lost read");

        var oldInputs = Study.Inputs.Where(a => a != Input.Lookup).ToArray();
        var old = Study.Record(Lane.ForgetTicket, oldInputs).Minimize();
        Require(Comparison.Compare(Study.Record(Lane.Sync, oldInputs).Minimize(), old).Difference == null, "no lookup");
        static int After(Table t, Input a) => t.Table.Move(t.Root, Array.IndexOf(t.Alphabet, a)).Next;
        Require(After(old, Input.CancelAck) == After(old, Input.LoseAck) &&
            After(broken, Input.CancelAck) != After(broken, Input.LoseAck), "lookup splits the group");
        var count = Refinement.CountAmbiguous(old, broken);
        Require(count > 0, "expected ambiguous old states");
        Console.WriteLine($"add Lookup: {old.Table.Count}->{broken.Table.Count} ambiguous={count}");
    }

    // Deliberately unsafe control. Only keep the first prefix with this screen
    // at each depth. CancelAck shadows LoseAck despite a different private ticket.
    static bool NaiveFindsDifference(Table left, Table right)
    {
        var queue = new Queue<(int, int)>();
        queue.Enqueue((left.Root, right.Root));
        var seen = new HashSet<(int, Screen)>();
        while (queue.TryDequeue(out var pair))
        for (int i = 0; i < left.Alphabet.Length; i++)
        {
            var x = left.Table.Move(pair.Item1, i);
            var y = right.Table.Move(pair.Item2, i);
            if (x.Reply.Value is not { } a || y.Reply.Value is not { } b) continue;
            if (a != b) return true;
            if (seen.Add((left.Table.View(x.Next), a.View))) queue.Enqueue((x.Next, y.Next));
        }
        return false;
    }
}
