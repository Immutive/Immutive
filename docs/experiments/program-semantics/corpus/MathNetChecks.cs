using Immutive.SemanticsAnalysis;

// Check exported graphs only. No call to the target or to the decision reader.
internal static class MathNetChecks
{
    internal static void Check(PredicateSummary predicate)
    {
        int width = predicate.Kind switch { WordKind.Int32 => 32, WordKind.Int64 => 64, _ => throw new InvalidDataException() };
        var yes = predicate.Condition(PredicateOutcome.True);
        var no = predicate.Condition(PredicateOutcome.False);
        var overflow = predicate.Condition(PredicateOutcome.Overflow);
        void Require(bool ok) { if (!ok) throw new InvalidDataException(predicate.Method); }
        Require(overflow.Root == 0 && overflow.Count == 0 && yes.Count + no.Count == UInt128.One << width);
        if (predicate.Method.Contains(".IsEven(") || predicate.Method.Contains(".IsOdd("))
        {
            int odd = predicate.Method.Contains(".IsOdd(") ? 1 : 0;
            Require(yes.Count == no.Count && yes.Root == 2 && no.Root == 2 &&
                yes.Nodes is [var a] && a == new WordDecision(0, 1 - odd, odd) &&
                no.Nodes is [var b] && b == new WordDecision(0, odd, 1 - odd));
            return;
        }
        Require(predicate.Method.Contains(".IsPowerOfTwo(") && yes.Count == (uint)(width - 1));
        // Enumerate accepting paths of true and rejecting paths of false.
        foreach (var (graph, terminal) in new[] { (yes, 1), (no, 0) })
        {
            var expected = Enumerable.Range(0, width - 1).Select(i => 1UL << i).ToHashSet();
            void Walk(int id, ulong used, ulong value)
            {
                if (id is 0 or 1)
                {
                    if (id == terminal) Require(used == ulong.MaxValue >> (64 - width) && expected.Remove(value));
                    return;
                }
                var (bit, zero, one) = graph.Nodes[id - 2];
                ulong mask = 1UL << bit;
                Require(bit >= 0 && bit < width && (used & mask) == 0);
                Walk(zero, used | mask, value);
                Walk(one, used | mask, value | mask);
            }
            Walk(graph.Root, 0, 0);
            Require(expected.Count == 0);
        }
    }
}
