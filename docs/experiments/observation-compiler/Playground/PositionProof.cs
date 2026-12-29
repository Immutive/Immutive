// The initial answer and every post-edit answer are observable. Only the position
// and the correct old/new row arrive with each edit. No later reads of the source.
internal static class PositionProof
{
    public static void Run()
    {
        const int n = 6;
        var binary = Words([0, 1], n);
        var counts = new HashSet<int>();
        int edits = 0;
        foreach (var word in binary)
        {
            int count = word.Sum();
            counts.Add(count);
            for (int i = 0; i < n; i++)
                for (int value = 0; value <= 1; value++)
                {
                    var next = (int[])word.Clone();
                    next[i] = value;
                    Require(count - word[i] + value == next.Sum());
                    edits++;
                }
        }
        // Distinct counts are visible immediately. The delta above needs no positions.
        Require(counts.Count == n + 1);

        int[] left = [1, 0, 1, 0], right = [1, 0, 0, 1];
        Require(left.Sum() == right.Sum() && First(left, 1) == First(right, 1));
        ApplyBoth(left, right, 0, 1, 0);
        Require(left.Sum() == right.Sum() && First(left, 1) == 2 && First(right, 1) == 3);

        int pairs = 0, hidden = 0;
        Check(binary);
        Check(Words([1, 2, 3], 4)); // No row clears both predicates at once.
        Check(Words([0, 1, 2, 3], 4));
        Require(pairs == 37_896 && hidden > 0);
        Console.WriteLine($"Count: {counts.Count} states, {edits} edits. First: {pairs} pairs, " +
            $"{hidden} with identical initial first positions. 1010/1001 clear #1 -> #3/#4.");

        void Check(int[][] words)
        {
            // Each of C distinct predicate vectors is allowed at every position.
            // Storing the vector sequence suffices. Pairwise witnesses force C^N states.
            for (int a = 0; a < words.Length; a++)
                for (int b = a + 1; b < words.Length; b++)
                {
                    var x = (int[])words[a].Clone();
                    var y = (int[])words[b].Clone();
                    if (First(x, 1) == First(y, 1) && First(x, 2) == First(y, 2)) hidden++;
                    int k = 0;
                    while (x[k] == y[k]) k++;
                    int differing = x[k] ^ y[k];
                    int flag = differing & -differing;
                    // Clear just this flag in the common prefix. A legal replacement
                    // always exists: one of the two differing vectors lacks the flag.
                    int clear = (x[k] & flag) == 0 ? x[k] : y[k];
                    for (int i = 0; i < k; i++)
                        if ((x[i] & flag) != 0) ApplyBoth(x, y, i, x[i], clear);
                    Require(First(x, flag) != First(y, flag));
                    pairs++;
                }
        }
    }

    private static int[][] Words(int[] alphabet, int length)
    {
        int[][] words = [[]];
        for (int i = 0; i < length; i++)
            words = words.SelectMany(w => alphabet.Select(v => w.Append(v).ToArray())).ToArray();
        return words;
    }

    private static int First(int[] rows, int flag) => Array.FindIndex(rows, v => (v & flag) != 0);

    private static void ApplyBoth(int[] x, int[] y, int index, int old, int value)
    {
        Require(x[index] == old && y[index] == old);
        x[index] = y[index] = value;
    }

    private static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Invalid count or first-position witness.");
    }
}
