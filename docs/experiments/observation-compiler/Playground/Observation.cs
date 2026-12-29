using System.Collections.Immutable;

// Retain a decision about this version of the data. Human approval, expiry
// and rules about intervening events are independent policies.
internal enum Review { Preserved, Reproved, Alternative, Reversed, NeedRows, Established }

internal sealed partial class Plan<T>
{
    public Observation Observe(Condition<T> target, int atLeast, int length, params Condition<T>[] facts) =>
        new(this, Id(target), atLeast, length, facts.Select(Id).ToArray());

    internal sealed class Observation
    {
        private readonly Plan<T> plan;
        private readonly int target, k, n;
        private readonly int[] ids;
        private readonly Formula[] known;
        private readonly Evidence engine;
        private readonly bool canBeTrue, canBeFalse;

        internal Observation(Plan<T> owner, int target, int k, int n, int[] ids)
        {
            if (ids.Distinct().Count() != ids.Length) throw new ArgumentException("Duplicate count selector.");
            (plan, this.target, this.k, this.n, this.ids) = (owner, target, k, n, ids);
            known = ids.Select(i => owner.formulas[i] ??
                throw new ArgumentException("The plan does not supply " + owner.Schema.Names[i])).ToArray();
            engine = Compile(n);
            var domain = engine.Range(new int[ids.Length], 0);
            (canBeTrue, canBeFalse) = (domain.Max >= k, domain.Min < k);
        }

        // Zero means that the evidence is already inconclusive. Null means the
        // opposite is impossible even after replacing every row. Otherwise the
        // nearest possible contrary world starts at an attained endpoint.
        private int? Distance(int min, int max)
        {
            if (!canBeTrue || !canBeFalse) return null;
            if (min >= k) return min - k + 1;
            return max < k ? k - max : 0;
        }

        private static bool Safe(int? distance, long editsSinceProof)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(editsSinceProof);
            return distance == null || editsSinceProof < distance;
        }

        private Evidence Compile(int length) => new(plan.Schema.Signatures, ids, target, length, k);
        private int[] Read(AnswerData summary)
        {
            if (summary.Owner != plan || summary.Length != n) throw new ArgumentException("Different plan or length.");
            var counts = new int[ids.Length];
            for (int j = 0; j < ids.Length; j++) counts[j] = known[j].Evaluate(n, summary.Counts);
            return counts;
        }

        public Proof Explain(AnswerData summary) => new(this, Read(summary));
        public Tracking Track(Snapshot snapshot) => new(this, snapshot, Read(snapshot.Detach()), [], 0, engine);
        public string Names(int mask) => mask == 0 ? "(total alone)" :
            string.Join(" + ", ids.Where((_, j) => (mask & (1 << j)) != 0).Select(i => plan.Schema.Names[i]));

        public sealed class Proof
        {
            private readonly Observation owner;
            private readonly int[] counts;
            private readonly Evidence.Finding result;
            internal Proof(Observation observation, int[] counts)
            {
                (owner, this.counts) = (observation, counts);
                result = owner.engine.Explain(counts);
            }
            public bool? Yes => result.Yes;
            public int Min => result.Min;
            public int Max => result.Max;
            public int? MinEditsToFlip => owner.Distance(Min, Max);
            public bool HoldsAfter(long editsSinceProof) => Safe(MinEditsToFlip, editsSinceProof);
            public ReadOnlySpan<int> Reasons => result.Reasons;
            public ReadOnlySpan<int> Changes => result.Changes;
            public ReadOnlySpan<int> Counts => counts;
            public string[] Explanations => result.Reasons.Select(owner.Names).ToArray();
            public string[] Risks => result.Changes.Select(owner.Names).ToArray();

            // Drop the facts that may change, before knowing their new values.
            public bool MayChange(params Condition<T>[] changed)
            {
                int bits = 0;
                foreach (var fact in changed)
                {
                    int index = Array.IndexOf(owner.ids, owner.plan.Id(fact));
                    if (index < 0) throw new ArgumentException("Fact outside this observation.");
                    bits |= 1 << index;
                }
                return MayChange(bits);
            }
            internal bool MayChange(int bits)
            {
                if (Yes == null) return true;
                foreach (int mask in Changes) if ((bits & mask) == mask) return true;
                return false;
            }

            public T[] Example(bool maximum, int? keep = null) =>
                owner.engine.Example(counts, keep ?? owner.engine.All, maximum)
                    .Select(i => owner.plan.Schema.Examples[i]).ToArray();

            // This tests the original proposition. To obtain reasons for the
            // *new* snapshot call Explain again. No implicit mutable subscription.
            public Review Check(AnswerData next) => CheckWith(owner, next);
            internal Review CheckWith(Observation question, AnswerData next)
            {
                if (question != owner) throw new ArgumentException("Different question.");
                int[] now = owner.Read(next);
                int changed = Difference(counts, now);
                if (!MayChange(changed)) return Review.Preserved;
                foreach (int mask in Reasons)
                    if (owner.engine.Decide(now, mask) == Yes) return Review.Reproved;
                bool? answer = owner.engine.Decide(now, owner.engine.All);
                if (answer == null) return Review.NeedRows;
                if (Yes == null) return Review.Established;
                return answer == Yes ? Review.Alternative : Review.Reversed;
            }

            internal static int Difference(ReadOnlySpan<int> before, ReadOnlySpan<int> now)
            {
                int bits = 0;
                for (int j = 0; j < before.Length; j++) if (before[j] != now[j]) bits |= 1 << j;
                return bits;
            }
        }

        // We know the current contents of every touched position. Only the other
        // positions remain unconstrained apart from their residual counts.
        public sealed class Tracking
        {
            private readonly Observation owner;
            private readonly int[] remaining;
            private readonly ImmutableHashSet<int> seen;
            private readonly int hits;
            private readonly Evidence residual;
            public Snapshot Current { get; }
            public int Seen => seen.Count;
            public int Min { get; }
            public int Max { get; }
            public bool? Yes => Min >= owner.k ? true : Max < owner.k ? false : null;
            public int? MinEditsToFlip => owner.Distance(Min, Max);
            public bool HoldsAfter(long editsSinceProof) => Safe(MinEditsToFlip, editsSinceProof);

            internal Tracking(Observation owner, Snapshot snapshot, int[] remaining,
                ImmutableHashSet<int> seen, int hits, Evidence residual)
            {
                this.owner = owner;
                (Current, this.remaining, this.seen, this.hits, this.residual) =
                    (snapshot, remaining, seen, hits, residual);
                var range = residual.Range(remaining, residual.All);
                (Min, Max) = (hits + range.Min, hits + range.Max);
            }

            public Tracking Set(int i, T value) => Visit(i, value);
            public Tracking Inspect(int i) => seen.Contains(i) ? this : Visit(i, Current[i]);

            private Tracking Visit(int i, T replacement)
            {
                var schema = owner.plan.Schema;
                int old = schema.Classify(Current[i]);
                int updated = schema.Classify(replacement);
                var next = Current.Set(i, replacement);
                int count = hits + ((updated >> owner.target) & 1);
                if (seen.Contains(i))
                    return new(owner, next, remaining, seen, count - ((old >> owner.target) & 1), residual);
                var rest = (int[])remaining.Clone();
                for (int j = 0; j < rest.Length; j++) rest[j] -= (old >> owner.ids[j]) & 1;
                int size = owner.n - Seen - 1;
                return new(owner, next, rest, seen.Add(i), count, owner.engine.ForLength(size) ?? owner.Compile(size));
            }
        }
    }
}
