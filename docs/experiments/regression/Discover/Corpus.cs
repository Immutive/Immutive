using Table = Graph<Input, Observed>;

// The reference and the repaired implementation must agree. Each other column
// is one independent, deliberately defective build of the same operation.
internal sealed record Corpus(Lane[] Faults, Candidate<Input[]>[] Words, Input[][] Shortest, int OneSided)
{
    public static readonly Lane[] Known =
        [Lane.IgnoreCancel, Lane.IgnoreConflict, Lane.ForgetTicket, Lane.UseDraft, Lane.DoubleRead];
    public static readonly Lane[] Extended = [..Known, Lane.RetryWhilePending];

    public Suite<Input[]> Select() => Cover.Minimum(Faults.Length, Words);

    public static Corpus Build(Lane[] faults, bool trace = true, Input[]? inputs = null)
    {
        if (faults.Length is < 1 or > 16 || faults.Distinct().Count() != faults.Length)
            throw new ArgumentException("Supply 1 to 16 distinct defects.");
        inputs ??= Study.Inputs;
        Table Read(Lane lane) => Study.Record(lane, inputs, trace).Minimize();
        var sync = Read(Lane.Sync);
        var delayed = Read(Lane.Delayed);
        var broken = faults.Select(Read).ToArray();
        var shortest = broken.Select(t => Comparison.Compare(sync, t).Difference ?? []).ToArray();
        var words = new List<Candidate<Input[]>>();
        int gaps = 0;
        var prefix = new Input[Study.Depth];
        Explore(sync.Root, delayed.Root, broken.Select(t => t.Root).ToArray(), 0, 0);
        return new(faults, words.ToArray(), shortest, gaps);

        void Explore(int left, int right, int[] variants, int mask, int depth)
        {
            for (int column = 0; column < inputs.Length; column++)
            {
                var a = sync.Table.Move(left, column);
                var b = delayed.Table.Move(right, column);
                if (a.Reply.Value is not { } expected || b.Reply.Value is not { } actual)
                {
                    if (a.Reply.Value.HasValue != b.Reply.Value.HasValue) gaps++;
                    continue;
                }
                if (expected != actual) throw new InvalidOperationException("Unresolved reference mismatch.");
                prefix[depth] = inputs[column];
                var targets = new int[variants.Length];
                int killed = mask;
                for (int i = 0; i < variants.Length; i++)
                {
                    // End this column after the first difference or unavailable input.
                    targets[i] = -1;
                    if (variants[i] < 0) continue;
                    var edge = broken[i].Table.Move(variants[i], column);
                    if (edge.Reply.Value is not { } observed) continue;
                    if (observed != expected) killed |= 1 << i;
                    else targets[i] = edge.Next;
                }
                int length = depth + 1;
                words.Add(new(killed, length, prefix[..length]));
                if (length < prefix.Length) Explore(a.Next, b.Next, targets, killed, length);
            }
        }
    }
}
