using System.Numerics;

internal enum Route { Counts, Index, Both, Insufficient }

internal sealed partial class Plan<T>
{
    // Detached evidence does not hold the original data. It is NOT an access-control boundary.
    internal readonly struct AnswerData(Plan<T> owner, int length, int[] counts, Positions? index)
    {
        internal Plan<T> Owner => owner;
        internal int Length => length;
        internal ReadOnlySpan<int> Counts => counts;
        internal void Histogram(Span<int> buffer) => index!.Histogram(buffer);
    }

    public Query Derive(Condition<T> target) => new(this, Id(target));

    internal sealed class Query
    {
        private readonly Plan<T> plan;
        private readonly int target;
        private readonly Basis basis;
        private readonly Formula? formula;
        private readonly int[] inputs;
        public Route Method { get; }

        internal Query(Plan<T> owner, int id)
        {
            (plan, target) = (owner, id);
            basis = plan.Counts;
            formula = plan.formulas[target];
            inputs = [];
            if (formula != null) { Method = Route.Counts; return; }
            if (plan.Positions is { } index)
            {
                if (index.Classes > 32) throw new NotSupportedException("At most 32 projection groups.");
                var rows = plan.Schema.Signatures;
                var groups = rows.Select(index.Group).ToArray();
                int[] indicators = Enumerable.Range(16, index.Classes).ToArray();
                // Each group population can be recovered from the internal position index.
                basis = new Basis(rows, indicators, groups);
                formula = basis.Derive(target);
                Method = Route.Index;
                if (formula == null)
                {
                    basis = new Basis(rows, [.. plan.keys, .. indicators], groups);
                    formula = basis.Derive(target);
                    Method = Route.Both;
                }
                inputs = basis.Keys;
            }
            if (formula == null) Method = Route.Insufficient;
        }

        public int? Read(AnswerData data)
        {
            if (data.Owner != plan) throw new ArgumentException("Evidence belongs to a different plan.");
            if (formula == null) return null;
            if (Method == Route.Counts) return formula.Evaluate(data.Length, data.Counts);
            Span<int> frequencies = stackalloc int[plan.Positions!.Classes];
            frequencies.Clear();
            data.Histogram(frequencies);
            Span<int> counts = stackalloc int[inputs.Length];
            for (int i = 0; i < inputs.Length; i++)
                counts[i] = inputs[i] >= 16 ? frequencies[inputs[i] - 16] :
                    data.Counts[Array.IndexOf(plan.keys, inputs[i])];
            return formula.Evaluate(data.Length, counts);
        }

        // In a counterexample both sides have identical class frequencies. Sorting by the
        // observed projection makes the stored position data identical at every index too.
        public (T[] Left, T[] Right) Counterexample()
        {
            var (l, r) = basis.Witness(target);
            T[] Expand(BigInteger[] weights)
            {
                if (weights.Aggregate(BigInteger.Zero, (a, b) => a + b) > 4096)
                    throw new NotSupportedException("Witness too large for expansion.");
                return Enumerable.Range(0, weights.Length)
                    .OrderBy(i => plan.Positions?.Group(plan.Schema.Signatures[i]) ?? 0)
                    .SelectMany(i => Enumerable.Repeat(plan.Schema.Examples[i], (int)weights[i])).ToArray();
            }
            return (Expand(l), Expand(r));
        }
    }
}
