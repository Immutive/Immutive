// With two known counts, a 2x2 contingency table has just one free integer.
// Each cell may force the target, allow either value, or be impossible.
internal sealed class Bounds
{
    private readonly int[] possible = new int[4];

    public Bounds(int[] signatures, int a, int b, int target)
    {
        foreach (int mask in signatures)
            possible[((mask >> a) & 1) | (((mask >> b) & 1) << 1)] |= 1 << ((mask >> target) & 1);
    }

    public (int Min, int Max) Range(int n, int aCount, int bCount)
    {
        if (n < 0 || (uint)aCount > n || (uint)bCount > n) throw new ArgumentOutOfRangeException();
        int offset = aCount - (n - bCount); // a + b - n, without overflowing
        int lo = Math.Max(0, offset), hi = Math.Min(aCount, bCount);
        // With x in both, the populations are (x-offset, a-x, b-x, x).
        // A missing cell must have population zero.
        if (possible[0] == 0) hi = Math.Min(hi, offset);
        if (possible[1] == 0) lo = Math.Max(lo, aCount);
        if (possible[2] == 0) lo = Math.Max(lo, bCount);
        if (possible[3] == 0) hi = 0;
        if (lo > hi) throw new ArgumentException("Impossible counts.");

        // Both extrema are linear in x. Each is attained at one endpoint.
        var left = At(lo);
        if (lo == hi) return left;
        var right = At(hi);
        return (Math.Min(left.Min, right.Min), Math.Max(left.Max, right.Max));

        (int Min, int Max) At(int x)
        {
            int min = 0, max = 0;
            ReadOnlySpan<int> sizes = [x - offset, aCount - x, bCount - x, x];
            for (int i = 0; i < 4; i++)
            {
                if (possible[i] == 2) min += sizes[i];
                if ((possible[i] & 2) != 0) max += sizes[i];
            }
            return (min, max);
        }
    }
}

internal sealed partial class Plan<T>
{
    public readonly record struct Decision(bool Yes, int Min, int Max, int RowsRead, int NodesVisited);
    public Threshold Compare(Condition<T> target, Condition<T> givenA, Condition<T> givenB) =>
        new(this, Id(target), Id(givenA), Id(givenB));

    internal sealed class Threshold
    {
        private readonly Bounds bounds;
        private readonly Plan<T> plan;
        private readonly int target, a, b;
        private readonly Formula first, second;

        internal Threshold(Plan<T> owner, int target, int a, int b)
        {
            (plan, this.target, this.a, this.b) = (owner, target, a, b);
            bounds = new(plan.Schema.Signatures, a, b, target);
            first = plan.formulas[a] ?? throw new ArgumentException("First count unavailable.");
            second = plan.formulas[b] ?? throw new ArgumentException("Second count unavailable.");
        }

        private (int A, int B) Known(AnswerData data)
        {
            if (data.Owner != plan) throw new ArgumentException("Wrong plan.");
            return (first.Evaluate(data.Length, data.Counts), second.Evaluate(data.Length, data.Counts));
        }

        public (int Min, int Max) Range(AnswerData data)
        {
            var (ca, cb) = Known(data);
            return bounds.Range(data.Length, ca, cb);
        }

        internal Decision Read(AnswerData data, Source<T> source, Positions? index, int k, Action<int>? trace)
        {
            var (ca, cb) = Known(data);
            int n = data.Length, hits = 0, visits = 0;
            var (min, max) = bounds.Range(n, ca, cb);
            bool ReadOne(int i)
            {
                trace?.Invoke(i);
                int m = plan.Schema.Classify(source[i]);
                ca -= (m >> a) & 1;
                cb -= (m >> b) & 1;
                hits += (m >> target) & 1;
                var rest = bounds.Range(--n, ca, cb);
                (min, max) = (hits + rest.Min, hits + rest.Max);
                return min >= k || max < k;
            }

            if (min < k && k <= max)
            {
                // With only B indexed, visit the smaller side first. Bounds still apply
                // if this ordering is unhelpful, or if we have no index at all.
                if (plan.firstMask == (1 << b) && plan.Positions is { TrackGroups: true, Classes: 2 })
                {
                    int group = cb < n - cb ? 2 : 1;
                    if (!index!.VisitUntil(group, 0, ReadOne, ref visits))
                        index.VisitUntil(3 ^ group, 0, ReadOne, ref visits);
                }
                else
                    for (int i = 0; i < data.Length; i++)
                        if (ReadOne(i)) break;
            }
            if (min < k && k <= max) throw new InvalidOperationException("Undecided after reading all rows.");
            return new(min >= k, min, max, data.Length - n, visits);
        }
    }
}
