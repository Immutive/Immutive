using static Evidence;

// Independent replay of the evidence. Never pass audit history into the
// receiver decisions. Even detecting a gap needs a surviving observer.
internal static class Projection
{
    public static IEnumerable<string> Test()
    {
        var world = Receiver.Build(Cases.Print, View.Volatile);
        var conflicts = Search.Infer(world).Conflicts;
        var initially = Receipt<bool>.Confirm(false);
        var lost = conflicts.First(f => f.Path[0].Event == "RequestLost");
        var reboot = conflicts.First(f => f.Path.Length > 1 && f.Path[1].Event == "Restart");
        var arrived = world.Nodes[reboot.Path[0].To];
        var after = world.Nodes[reboot.Path[1].To];
        var untouched = world.Nodes[lost.Path[0].To];
        Require(arrived.Recorded && !after.Recorded && !untouched.Recorded &&
                after.Runs == 1 && untouched.Runs == 0, "ambiguous prefix missing");

        var missing = initially.Observe(untouched.Recorded, 1);
        var replay = initially.Observe(arrived.Recorded, 1).Observe(after.Recorded, 2);
        var gap = initially.Observe(after.Recorded, 2, complete: false);
        Require(missing.CanReuse(2, true) && replay.CanReuse(2) && !replay.CanReuse(2, true)
                && gap.CanReuse(2) && !gap.CanReuse(2, true), "history projection");
        yield return $"No delivery | unchanged at end={missing.CanReuse(2)} throughout={missing.CanReuse(2, true)}";
        yield return $"Executed, reply lost, restart | unchanged at end={replay.CanReuse(2)} throughout={replay.CanReuse(2, true)}";
        yield return $"Reported history gap | unchanged at end={gap.CanReuse(2)} throughout={gap.CanReuse(2, true)}";

        var replace = Receiver.Build(Cases.Replace, View.Blind);
        var table = Search.Infer(replace).Frontier.Single().Table;
        int current = 0;
        Vertex Follow(string label)
        {
            var e = replace.Nodes[current].Edges.Single(e => e.Event == label && Search.Enabled(e, table));
            current = e.To;
            return replace.Nodes[current];
        }
        var first = Follow("Send.Apply.ReplyLost");
        Follow("Query.Retry");
        var second = Follow("Send.Apply");
        var value = Cases.Replace.Apply(Cases.Replace.Initial);
        var sameValue = Receipt<Retry.Snapshot>.Confirm(value).Observe(Cases.Replace.Apply(value), 1);
        var sameCount = Receipt<int>.Confirm(first.Runs).Observe(second.Runs, 1);
        Require(second.Complete && sameValue.CanReuse(1) && !sameCount.CanReuse(1), "different observations");
        yield return $"Replace twice | value unchanged={sameValue.CanReuse(1)} execution count unchanged={sameCount.CanReuse(1)}";
    }
}
