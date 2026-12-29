// Run the old and the new segment tables on the same word, to a fixed point.
// Track only min(length, cap). All longer words in a bucket must agree before we skip input.
internal sealed class Reuse
{
    public Segments Old { get; }
    public Segments Target { get; }
    private readonly short[,] summary, answer;
    private readonly int cap;
    public int Pairs { get; }

    public Reuse(Segments old, Segments target, int lengthCap = 0)
    {
        if (lengthCap is < 0 or > 12) throw new ArgumentOutOfRangeException(nameof(lengthCap));
        (Old, Target, cap) = (old, target, lengthCap);
        summary = new short[old.Count, cap + 1];
        answer = new short[old.Count, cap + 1];
        var zero = (old.Summarize([false]), target.Summarize([false]));
        var one = (old.Summarize([true]), target.Summarize([true]));
        var seen = new HashSet<(byte, byte, int)>();
        var pending = new Queue<(byte, byte, int)>();
        Add(0, 0, 0);
        while (pending.TryDequeue(out var p))
        {
            var (a, b, size) = p;
            int next = Math.Min(size + 1, cap);
            Add(old.Join(a, zero.Item1), target.Join(b, zero.Item2), next);
            Add(old.Join(a, one.Item1), target.Join(b, one.Item2), next);
        }
        Pairs = seen.Count;

        void Add(byte a, byte b, int size)
        {
            if (!seen.Add((a, b, size))) return;
            pending.Enqueue((a, b, size));
            Include(ref summary[a, size], b);
            Include(ref answer[a, size], target.Found(b) ? 1 : 0);
        }

        // Zero = not visited. Positive = unique value + 1. Negative = ambiguous.
        static void Include(ref short slot, int value)
        {
            if (slot == 0) slot = (short)(value + 1);
            else if (slot != value + 1) slot = -1;
        }
    }

    public int Summary(byte id, int length) => summary[id, Math.Min(length, cap)] - 1;
    public int Answer(byte id, int length) => answer[id, Math.Min(length, cap)] - 1;
}

internal sealed partial class Row
{
    // Read-only query. Always retain the original bits, even if this query skips them.
    public bool Ask(Reuse reuse, out int read, out int visits)
    {
        if (table != reuse.Old) throw new ArgumentException("Wrong source observation.", nameof(reuse));
        read = 0;
        visits = 0;
        int answer = reuse.Answer(summary, Length);
        if (answer >= 0) { visits++; return answer == 1; }
        return reuse.Target.Found(Translate(reuse, ref read, ref visits));
    }

    private byte Translate(Reuse reuse, ref int read, ref int visits)
    {
        visits++;
        int known = reuse.Summary(summary, Length);
        if (known >= 0) return (byte)known;
        if (page != null)
        {
            read += Length;
            return reuse.Target.Summarize(page);
        }
        byte a = left!.Translate(reuse, ref read, ref visits);
        if (reuse.Target.Found(a)) return a; // Any match absorbs every suffix.
        byte b = right!.Translate(reuse, ref read, ref visits);
        return reuse.Target.Join(a, b);
    }
}
