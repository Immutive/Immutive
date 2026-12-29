// T is the immutable answer the person saw, with equality matching that promise.
// Keep a separate receipt on each branch. Observe once per visible revision.
internal sealed class Receipt<T>
{
    private readonly T confirmed;
    private readonly long tick;
    private readonly long? expiry;
    private readonly bool matches;
    public bool EverChanged { get; }
    public bool HistoryComplete { get; }

    private Receipt(T confirmed, long tick, long? expiry, bool matches, bool changed, bool complete) =>
        (this.confirmed, this.tick, this.expiry, this.matches, EverChanged, HistoryComplete) =
        (confirmed, tick, expiry, matches, changed, complete);

    public static Receipt<T> Confirm(T answer, long at = 0, long? expiresAt = null)
    {
        if (expiresAt < at) throw new ArgumentOutOfRangeException(nameof(expiresAt));
        return new(answer, at, expiresAt, true, false, true);
    }

    // Set complete to false if intervening visible answers may have been missed.
    public Receipt<T> Observe(T answer, long at, bool complete = true)
    {
        if (at < tick) throw new ArgumentOutOfRangeException(nameof(at));
        bool same = EqualityComparer<T>.Default.Equals(confirmed, answer);
        return new(confirmed, at, expiry, same, EverChanged || !same, HistoryComplete && complete);
    }

    public bool CanReuse(long now, bool everyStep = false)
    {
        if (now < tick) throw new ArgumentOutOfRangeException(nameof(now));
        return matches && !(now >= expiry) && (!everyStep || (HistoryComplete && !EverChanged));
    }
}

internal static class ReceiptChecks
{
    public static void Run()
    {
        // Compare each prefix of every branching history to independent replay.
        var path = new (int Value, bool Complete)[5];
        int checks = 0, final = 0, continuous = 0;
        foreach (long? expiry in new long?[] { null, 4 })
        for (int initial = 0; initial < 3; initial++)
        {
            void Visit(Receipt<int> state, int depth)
            {
                for (int now = depth; now <= depth + 1; now++)
                {
                    bool same = depth == 0 || path[depth - 1].Value == initial;
                    bool valid = same && (!expiry.HasValue || now < expiry.Value);
                    bool uninterrupted = valid && path.Take(depth).All(x => x.Complete && x.Value == initial);
                    if (state.CanReuse(now) != valid || state.CanReuse(now, everyStep: true) != uninterrupted)
                        throw new InvalidOperationException("Receipt disagrees with replay");
                    checks++;
                    if (valid) final++;
                    if (uninterrupted) continuous++;
                }
                if (depth == path.Length) return;
                for (int answer = 0; answer < 3; answer++)
                for (int gap = 0; gap <= 1; gap++)
                {
                    path[depth] = (answer, gap == 0);
                    Visit(state.Observe(answer, depth + 1, complete: gap == 0), depth + 1);
                }
            }
            Visit(Receipt<int>.Confirm(initial, expiresAt: expiry), 0);
        }

        var start = Receipt<bool>.Confirm(true, at: 1, expiresAt: 4);
        var batch = start.Observe(true, 2);
        var sequential = start.Observe(false, 2).Observe(true, 2);
        var missing = start.Observe(true, 2, complete: false).Observe(true, 3);
        if (!batch.CanReuse(3, true) || batch.CanReuse(4) || batch.CanReuse(5) ||
            !sequential.CanReuse(3) || sequential.CanReuse(3, true) || !sequential.EverChanged ||
            !missing.CanReuse(3) || missing.CanReuse(3, true) || missing.HistoryComplete)
            throw new InvalidOperationException("Batch, history, expiry or branch mismatch");
        try { batch.Observe(true, 1); throw new InvalidOperationException("Clock went backwards"); }
        catch (ArgumentOutOfRangeException) { }
        Console.WriteLine($"Receipt replay: {checks} comparisons, reuse final={final}, every-step={continuous}");
    }
}
