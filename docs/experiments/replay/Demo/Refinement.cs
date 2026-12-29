// #336: which old summaries have more than one possible new interpretation?
// Replay the old alphabet on both tables. Adding Lookup can split one old
// group even if neither history used Lookup.
internal static class Refinement
{
    public static int CountAmbiguous(Graph<Input, Observed> old, Graph<Input, Observed> expanded)
    {
        int[] columns = old.Alphabet.Select(a => Array.IndexOf(expanded.Alphabet, a)).ToArray();
        if (columns.Contains(-1)) throw new ArgumentException("not an extension");
        var reached = new HashSet<(int Old, int New)>();
        var queue = new Queue<(int, int)>();
        queue.Enqueue((old.Root, expanded.Root));
        while (queue.TryDequeue(out var pair))
        {
            if (!reached.Add(pair)) continue;
            for (int i = 0; i < columns.Length; i++)
            {
                var x = old.Table.Move(pair.Item1, i);
                var y = expanded.Table.Move(pair.Item2, columns[i]);
                if (x.Reply != y.Reply) throw new InvalidOperationException("old behavior changed");
                if (x.Reply.Value.HasValue) queue.Enqueue((x.Next, y.Next));
            }
        }
        return reached.GroupBy(p => p.Old).Count(g => g.Count() > 1);
    }
}
