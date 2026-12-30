using static Immutive.Invariants.InvariantQuery;

namespace Trial;

internal static class Compare
{
    // The caller picks one permitted field. Never infer edit rights from a violation.
    internal static void Nearest<T>(string name, int min, int max, int wanted,
        Func<int, T?> apply, Func<T, int> read, int expected, int attempts) where T : class
    {
        IEnumerable<int> Candidates() => Integers(min, max, nearestTo: wanted);
        var partial = Scan(Candidates(), apply, attempts - 1, maxMatches: 1);
        if (partial.IsFeasible is not null || partial.CheckedCount != attempts - 1 || partial.IsComplete)
            throw new InvalidOperationException("Unexplored choices are not impossible");

        int Check(int value, T model, int count, bool complete)
        {
            if (value != expected || read(model) != expected || count != attempts || complete)
                throw new InvalidOperationException(name);
            return value;
        }

        // Measure the same observation using a dedicated loop with the same lookahead.
        int Manual()
        {
            using var it = Candidates().GetEnumerator();
            int count = 0;
            while (it.MoveNext() && count < 16)
            {
                int value = it.Current;
                count++;
                if (apply(value) is { } model)
                    return Check(value, model, count, !it.MoveNext());
            }
            throw new InvalidOperationException(name);
        }

        int Find()
        {
            var result = Scan(Candidates(), apply, maxChecks: 16, maxMatches: 1);
            var match = result.Matches[0];
            return Check(match.Input, match.Model, result.CheckedCount, result.IsComplete);
        }

        Measure.Case(name + "-manual", 512, Manual);
        Measure.Case(name + "-scan", 512, Find);
    }

    internal static void Impossible<T>(int min, int max, Func<int, T?> apply) where T : class
    {
        var result = Scan(Integers(min, max), apply, max - min + 1, maxMatches: 1);
        if (!result.IsComplete || result.CheckedCount != max - min + 1 || result.IsFeasible != false)
            throw new InvalidOperationException("Expected no solution in this field");
    }
}
