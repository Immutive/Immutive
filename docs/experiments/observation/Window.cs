// All windows have exactly width entries. An empty or short row never matches.
internal sealed class Window(int width, Func<ReadOnlySpan<bool>, bool> matches)
{
    public LocalCount Local { get; } = new(width, matches);

    public Segments Compile()
    {
        var (scanner, start) = Scanner();
        return Segments.From(scanner, start);
    }

    public (Machine<bool, bool> Table, int Start) Scanner()
    {
        // Enumerate predicate inputs, not documents. Reject before allocating large tables.
        if (width > 12) throw new NotSupportedException("Width > 12. Use Local instead.");
        int size = 1 << width;
        var truth = new bool[size];
        Span<bool> bits = stackalloc bool[width];
        for (int x = 0; x < size; x++)
        {
            for (int i = 0; i < width; i++) bits[i] = (x & (1 << (width - 1 - i))) != 0;
            truth[x] = matches(bits);
        }

        // 0 = found. Otherwise a leading 1 encodes length, followed by up to width-1 bits.
        int Append(int state, bool bit)
        {
            if (state == 0) return 0;
            int word = state * 2 + (bit ? 1 : 0);
            if (word < size) return word;
            if (truth[word - size]) return 0;
            return (size / 2) | (word & (size / 2 - 1));
        }

        int first = truth.Contains(true) ? 0 : 1;
        var scan = Observation.Compile(Enumerable.Range(first, size - first).ToArray(),
            new[] { false, true }, s => s == 0, (s, bit) => (Append(s, bit), false));
        return (scan.Table, scan.Map[1 - first]);
    }
}

// A segment is identified by its effect on EVERY possible incoming scanner state.
// This supports ordered concatenation, including matches spanning a cut.
internal sealed class Segments
{
    private readonly byte[,] join;
    private readonly bool[] found;
    public int Count => found.Length;
    public int ScannerStates { get; }
    public bool Found(byte id) => found[id];
    public byte Join(byte left, byte right) => join[left, right];
    private readonly byte[,] append;
    public byte Summarize(ReadOnlySpan<bool> data)
    {
        byte id = 0;
        foreach (bool bit in data) id = append[id, bit ? 1 : 0];
        return id;
    }

    private Segments(byte[,] join, bool[] found, byte[,] append, int states) =>
        (this.join, this.found, this.append, ScannerStates) = (join, found, append, states);

    public static Segments From(Machine<bool, bool> scanner, int start)
    {
        const int cap = 256;
        var index = new Dictionary<int[], int>(EqualityComparer<int[]>.Create(
            (x, y) => x.AsSpan().SequenceEqual(y), x =>
            {
                var hash = new HashCode();
                foreach (int i in x) hash.Add(i);
                return hash.ToHashCode();
            }));
        var effects = new List<int[]>();
        var words = new List<(int Parent, int Bit)>();
        int Intern(int[] transform, int parent, int bit)
        {
            if (index.TryGetValue(transform, out int existing)) return existing;
            int id = effects.Count;
            if (id == cap) throw new NotSupportedException(
                $"More than {cap} segments ({scanner.Count} scanner states). Use Local instead.");
            index.Add(transform, id);
            effects.Add(transform);
            words.Add((parent, bit));
            return id;
        }

        Intern(Enumerable.Range(0, scanner.Count).ToArray(), 0, 0); // empty word
        var transitions = new List<byte>();
        for (int i = 0; i < effects.Count; i++)
        for (int bit = 0; bit < 2; bit++)
        {
            int[] transform = effects[i].Select(s => scanner.Move(s, bit).Next).ToArray();
            transitions.Add((byte)Intern(transform, i, bit));
        }

        int n = effects.Count;
        var append = new byte[n, 2];
        var join = new byte[n, n];
        var found = new bool[n];
        for (int left = 0; left < n; left++)
        {
            found[left] = scanner.View(effects[left][start]);
            for (int bit = 0; bit < 2; bit++)
                append[left, bit] = transitions[2 * left + bit];
        }
        for (int left = 0; left < n; left++)
        {
            join[left, 0] = (byte)left;
            for (int right = 1; right < n; right++)
            {
                var (prefix, bit) = words[right];
                join[left, right] = append[join[left, prefix], bit];
            }
        }
        return new(join, found, append, scanner.Count);
    }
}
