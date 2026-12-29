internal static class Checks
{
    public static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    public static void Limits()
    {
        // This goal permits unbounded growth in the test window. Exhausting
        // the budget must never yield a partial list of sufficient contracts.
        var growing = Cases.Print with { Safe = _ => true, Complete = Retry.Goals.AtLeastOne };
        try { Derive.Explore(growing, Policy.Candidates().First(), 32); }
        catch (Inconclusive) { return; }
        throw new InvalidOperationException("A partial exploration returned an answer");
    }

    public static void Hand<T>(Goal<T> goal, Func<T, int> units, int amount) where T : struct
    {
        var cases = File.ReadLines("Hand.csv").Skip(1).Select(line => line.Split(',')).GroupBy(row => row[0]).ToArray();
        Require(cases.Length == 13 && cases.Sum(c => c.Count()) == 33, "manual case count");
        foreach (var scenario in cases)
        {
            var first = scenario.First();
            var policy = Policy.Candidates().Single(p => p.Name == first[1]);
            var model = new Protocol<T>(goal, policy);
            var state = model.Start;
            string outcome = "Open";
            foreach (var row in scenario)
            {
                Require(outcome == "Open" && row[1] == first[1] && row[2] == first[2], scenario.Key);
                var move = model.Steps(state).Single(e => e.Event == row[3] && ((int)e.BlockedBy & int.Parse(row[2])) == 0);
                var s = move.To;
                outcome = model.Violation(s) != null ? "Unsafe" :
                    s.Rank == 0 ? "Complete" : move.Reliable && state.Equals(s) ? "Stuck" : "Open";
                Require(move.Observed == row[4] && s.Runs == int.Parse(row[5]) &&
                        units(s.Value) == amount * int.Parse(row[5]) &&
                        s.Recorded == (row[6] == "1") && s.Pending == (row[7] == "1") &&
                        s.Next.ToString() == row[8] && outcome == row[9], $"{goal.Name} {string.Join(',', row)}");
                state = s;
            }
            Require(outcome != "Open", scenario.Key);
        }
    }

    public static void Replay<T>(Goal<T> goal, Policy policy, int mask, Failure failure) where T : struct
    {
        var model = new Protocol<T>(goal, policy);
        var s = model.Start;
        bool loop = false;
        int guards = 0;
        foreach (var step in failure.Path)
        {
            Require(model.Violation(s) == null && !loop, "continued a failed prefix");
            var edge = model.Steps(s).Single(e => Step.From(e) == step && ((int)e.BlockedBy & mask) == 0);
            guards |= (int)edge.BlockedBy;
            loop = edge.Reliable && edge.To.Equals(s);
            s = edge.To;
        }
        Require(guards == failure.Blockers &&
            (failure.Progress ? loop : model.Violation(s) == failure.Reason), "invalid witness");
    }

    public static void Decisions(string job, Analysis[] results)
    {
        // Independent fixture expectations. Neither Steps nor Explore calls this.
        var optima = Derive.MinimalContracts(results);
        var sameId = results.Single(r => r.Policy.Name == "SSS");
        var status = results.Single(r => r.Policy.Name == "QQS");
        if (job == "Replace")
        {
            Require(optima.SequenceEqual([0]) && sameId.Solutions.SequenceEqual([2]), job);
        }
        else
        {
            Require(optima.SequenceEqual([31, 111]) && sameId.Solutions.SequenceEqual([31]) &&
                    status.Solutions.SequenceEqual(optima), job);
            Require(!results.Single(r => r.Policy.Name == "Fresh").Safe(127), "fresh retry");
            Require(!results.Single(r => r.Policy.Name == "QSS").Safe(111), "retry on query timeout");
        }
        foreach (string policy in new[] { "QQQ", "HHH" })
        {
            var waiting = results.Single(r => r.Policy.Name == policy);
            Require(waiting.Safe(127) && !waiting.Progress(127), policy);
        }
    }
}
