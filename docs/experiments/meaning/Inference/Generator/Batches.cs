// Compiled into the consumer as the fixed library part of the experiment.
internal static class DeriveBatches
{
    // Maximise the number of disjoint batches such that every union passes.
    // Subsets need not be monotone: two failing changes can cancel out.
    internal static ulong[]? Split(ulong edits, ulong relevant, global::System.Func<ulong, bool> preserves)
    {
        var rest = edits & relevant;
        int width = global::System.Numerics.BitOperations.PopCount(rest);
        if (width > 8) throw new global::System.NotSupportedException("At most 8 relevant edits.");
        if (!preserves(rest)) return null;
        ulong[] best = rest == 0 ? [] : [rest];
        var memo = new global::System.Collections.Generic.Dictionary<ulong, bool>();
        var groups = new ulong[width];
        var unions = new ulong[1 << width];
        Search(rest, 0);

        // An edit outside the static cone cannot affect this observation in ANY branch.
        var extra = edits & ~relevant;
        var result = new ulong[best.Length + global::System.Numerics.BitOperations.PopCount(extra)];
        best.CopyTo(result, 0);
        for (int i = best.Length; extra != 0; extra &= extra - 1) result[i++] = LowBit(extra);
        return result;

        void Search(ulong left, int depth)
        {
            if (depth + global::System.Numerics.BitOperations.PopCount(left) <= best.Length) return;
            if (left == 0) { best = groups[..depth]; return; }

            // Always include the lowest remaining bit to visit each partition once.
            var first = LowBit(left);
            var other = left ^ first;
            ulong part = 0;
            do
            {
                groups[depth] = first | part;
                int count = 1 << depth;
                int i = 0;
                for (; i < count; i++)
                {
                    ulong combined = unions[i] | groups[depth];
                    if (!memo.TryGetValue(combined, out bool ok)) memo[combined] = ok = preserves(combined);
                    if (!ok) break;
                    unions[count + i] = combined;
                }
                if (i == count) Search(other ^ part, depth + 1);
                if (best.Length == width) return;
                part = unchecked(part - other) & other;
            } while (part != 0);
        }

        static ulong LowBit(ulong bits) => bits & unchecked(0UL - bits);
    }
}
