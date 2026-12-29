using System.Numerics;
using System.Text;

// Each column represents a possible kind of row. A count is the dot product of
// a predicate's 0/1 vector with the (unknown) multiplicities of those kinds.
internal sealed class Basis
{
    private readonly int[] signatures;
    private readonly List<(int Pivot, BigInteger[] Row)> pivots = [];
    private readonly int[] keys;
    public int[] Keys => (int[])keys.Clone();

    // Extra indicator columns 16+i describe the observed projection classes.
    private readonly int[]? groups;
    public Basis(int[] signatures, int[] known, int[]? groups = null)
    {
        if (signatures.Length == 0 || signatures.Any(s => (uint)s > ushort.MaxValue))
            throw new ArgumentException("Expected at least one 16-bit signature.", nameof(signatures));
        this.signatures = (int[])signatures.Clone();
        if (groups != null && groups.Length != signatures.Length) throw new ArgumentException(nameof(groups));
        this.groups = groups == null ? null : (int[])groups.Clone();
        var selected = new List<int>();
        Add(-1); // The total N is always available, even if no predicates are known.
        foreach (int key in known)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)key, groups == null ? 16u : 48u);
            if (Add(key)) selected.Add(key);
        }
        keys = selected.ToArray();
    }

    private bool Add(int key)
    {
        var row = Reduce(key);
        int pivot = Array.FindIndex(row, 0, signatures.Length, x => !x.IsZero);
        if (pivot < 0) return false;
        if (row[pivot].Sign < 0)
            for (int j = 0; j < row.Length; j++) row[j] = -row[j];
        pivots.Add((pivot, row));
        return true;
    }

    // Fraction-free elimination. The tail tracks the exact combination of
    // [N, independent counts..., candidate] that produced the remaining row.
    private BigInteger[] Reduce(int key)
    {
        int n = signatures.Length;
        var row = new BigInteger[n + pivots.Count + 1];
        for (int j = 0; j < n; j++)
            if (key < 0 || (key < 16 ? (signatures[j] & (1 << key)) != 0 : groups![j] == key - 16)) row[j] = 1;
        row[^1] = 1;
        foreach (var (p, basis) in pivots)
        {
            var factor = row[p];
            if (factor.IsZero) continue;
            if (!basis[p].IsOne)
                for (int j = 0; j < row.Length; j++) row[j] *= basis[p];
            for (int j = 0; j < basis.Length; j++) row[j] -= factor * basis[j];
        }
        BigInteger gcd = row[^1];
        for (int j = 0; !gcd.IsOne && j < row.Length; j++)
            gcd = BigInteger.GreatestCommonDivisor(gcd, row[j]);
        if (!gcd.IsOne)
            for (int j = 0; j < row.Length; j++) row[j] /= gcd;
        return row;
    }

    public Formula? Derive(int target)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)target, 16u);
        var row = Reduce(target);
        if (Array.FindIndex(row, 0, signatures.Length, x => !x.IsZero) >= 0) return null;
        return new Formula(keys, row[signatures.Length..^1].Select(x => -x).ToArray(), row[^1]);
    }

    public (BigInteger[] Left, BigInteger[] Right) Witness(int target)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)target, 16u);
        var row = Reduce(target);
        int free = Array.FindIndex(row, 0, signatures.Length, x => !x.IsZero);
        if (free < 0) throw new InvalidOperationException("The target is determined.");

        // Back-substitute a null vector of the known observations. Its two
        // nonnegative parts agree on N and every known count but not the target.
        var delta = new BigInteger[signatures.Length];
        delta[free] = row[free].Sign;
        for (int i = pivots.Count - 1; i >= 0; i--)
        {
            var (p, basis) = pivots[i];
            BigInteger sum = 0;
            for (int j = 0; j < delta.Length; j++) sum += basis[j] * delta[j];
            var divisor = BigInteger.GreatestCommonDivisor(sum, basis[p]);
            var scale = basis[p] / divisor;
            if (!scale.IsOne)
                for (int j = 0; j < delta.Length; j++) delta[j] *= scale;
            delta[p] = -sum / divisor;
        }
        return (delta.Select(x => BigInteger.Max(x, 0)).ToArray(),
                delta.Select(x => BigInteger.Max(-x, 0)).ToArray());
    }
}

internal sealed class Formula(int[] keys, BigInteger[] weights, BigInteger denominator)
{
    // Counts must come from the same snapshot, in Basis.Keys order.
    public int Evaluate(int total, ReadOnlySpan<int> counts)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        if (counts.Length != keys.Length) throw new ArgumentException("Expected the independent counts.");
        BigInteger numerator = weights[0] * total;
        for (int i = 0; i < counts.Length; i++)
        {
            if ((uint)counts[i] > total) throw new ArgumentOutOfRangeException(nameof(counts));
            numerator += weights[i + 1] * counts[i];
        }
        var answer = BigInteger.DivRem(numerator, denominator, out var remainder);
        if (!remainder.IsZero || answer.Sign < 0 || answer > total)
            throw new ArgumentException("These counts do not yield a valid target count.");
        return (int)answer;
    }

    public string Describe(string[] names)
    {
        var text = new StringBuilder();
        for (int i = 0; i < weights.Length; i++)
        {
            var w = weights[i];
            if (w.IsZero) continue;
            if (text.Length > 0) text.Append(w.Sign < 0 ? " - " : " + ");
            else if (w.Sign < 0) text.Append('-');
            if (!BigInteger.Abs(w).IsOne) text.Append(BigInteger.Abs(w)).Append(" * ");
            text.Append(i == 0 ? "N" : names[keys[i - 1]]);
        }
        if (text.Length == 0) return "0";
        return denominator.IsOne ? text.ToString() : $"({text}) / {denominator}";
    }
}
