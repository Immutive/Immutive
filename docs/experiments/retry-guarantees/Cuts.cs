// One bit per guarantee. A failure mask lists the guarantees whose absence
// made a bad path possible. Enforcing any one of those bits blocks that path.
internal static class Cuts
{
    public static int[] Minimal(IEnumerable<int> sets)
    {
        ArgumentNullException.ThrowIfNull(sets);
        var frontier = new List<int>();
        foreach (int set in sets)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(set);
            Include(frontier, set);
        }
        return frontier.Order().ToArray();
    }

    public static int[] Hit(IEnumerable<int> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);
        // Initially the empty set blocks every path seen so far.
        List<int> solutions = [0];
        foreach (int failure in Minimal(failures))
        {
            if (failure == 0) return []; // No available guarantee can stop this path.
            var next = new List<int>();
            foreach (int solution in solutions)
            {
                if ((solution & failure) != 0)
                    Include(next, solution);
                else
                    for (int bits = failure; bits != 0; bits &= bits - 1)
                        Include(next, solution | (bits & -bits));
            }
            solutions = next;
        }
        return solutions.Order().ToArray();
    }

    // Keep only incomparable minima. Every extension of a discarded superset
    // can be matched or improved by starting with the retained subset.
    private static void Include(List<int> frontier, int candidate)
    {
        foreach (int current in frontier)
            if ((current & candidate) == current)
                return;
        frontier.RemoveAll(current => (current & candidate) == candidate);
        frontier.Add(candidate);
    }
}
