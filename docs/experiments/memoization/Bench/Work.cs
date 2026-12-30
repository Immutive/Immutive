using System.Globalization;

internal sealed record Work(string Name, int Reuse, int Passes = 1, int Keys = 16,
    int Width = 64, int Output = 0, int Threads = 1, int Count = 8000)
{
    [ThreadStatic] public static int Evaluations;

    public static IEnumerable<Work> Cases()
    {
        foreach (int passes in new[] { 0, 1, 16 })
            foreach (int reuse in new[] { 0, 10, 25, 50, 75, 90, 95, 99, 100 })
                yield return new("rate", reuse, passes, Count: passes == 16 ? 2000 : 8000);

        foreach (int keys in new[] { 1, 64, 256 })
        {
            yield return new("reload", 100, 16, keys, Count: 2000);
            yield return new("cycle", 100, 16, keys, Count: 2000);
        }

        foreach (int width in new[] { 16, 1024, 4096 })
            yield return new("reload", 100, 1, Width: width, Count: 2000);

        foreach (int output in new[] { 128, 4096 })
            foreach (int reuse in new[] { 0, 50, 100 })
                yield return new("preview", reuse, Output: output, Count: 1000);

        foreach (int threads in new[] { 1, 2, 4 })
        {
            yield return new("parallel", 50, 16, Threads: threads);
            yield return new("parallel", 100, 1, Keys: 1, Threads: threads, Count: 80000);
            yield return new("race", 0, 16, Threads: threads, Count: 2000);
        }

        yield return new("first", 0, Count: 500);
        yield return new("failure", 100, Keys: 1, Count: 200);
    }

    // Text analysis: count characters over each threshold. Zero passes
    // measures a length-only query. The preview models a fixed-width output.
    public Projection Compute(Row input)
    {
        ++Evaluations;
        string text = input.Text;
        if (text[0] == '!') throw new FormatException();
        int score = text.Length;
        for (int pass = 0; pass < Passes; pass++)
            foreach (char ch in text)
                score += ch > 'A' + pass ? 1 : 0;
        return new(score, Output == 0 ? null : new string((char)('A' + score % 26), Output));
    }

    private string Text(int id)
    {
        if (Name == "failure") return "!" + new string('A', Width - 1);
        return id.ToString("D8", CultureInfo.InvariantCulture).PadRight(Width, (char)('A' + id % 26));
    }

    // All arms receive the same trace, with fresh wrappers on each trial.
    // The shuffled set of repeats is deterministic and has an exact cardinality.
    public (int[] Indices, string[] Texts) Trace()
    {
        var indices = Enumerable.Range(0, Count)
            .Select(i => i < Count * Reuse / 100 ? i % Keys : i + Keys).ToArray();
        if (Name == "rate" || Reuse is > 0 and < 100) new Random(566).Shuffle(indices);
        if (Name == "race")
            for (int i = 0; i < Count; i++) indices[i] = Keys + i % (Count / Threads);
        return (indices, Enumerable.Range(0, Keys + Count).Select(Text).ToArray());
    }
}
