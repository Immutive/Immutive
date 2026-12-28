// One extra table per snapshot irrespective of the number of input rows.
// Keep the source itself to recover old projections when a branch changes.
internal sealed class Bins
{
    private readonly Shared<Line> source;
    private readonly Bin[] bins;
    public decimal Total { get; }
    public FoldStats Stats { get; }
    public bool SequentialFallback { get; }

    public static Bins Capture(Order order) => new(order, null);
    public Bins Update(Order next) => new(next, this);

    private Bins(Order order, Bins? prior)
    {
        ArgumentNullException.ThrowIfNull(order.Lines, "source");
        source = order.Lines;
        if (prior?.source.Count != source.Count) prior = null;
        var work = new Work(prior?.bins ?? new Bin[29]);
        try
        {
            if (prior == null)
                foreach (var item in source) work.Apply(item, true);
            else
                Changes.Visit(prior.source, source, ref work);
        }
        catch (ArithmeticException)
        {
            // An earlier addition might fail before the offending projection.
            _ = Pricing.Total(order);
            throw;
        }
        bins = work.Table;
        Stats = new(0, prior == null ? 0 : source.Count - work.Compared, work.Compared, work.Projected, 0);
        if (prior != null && ReferenceEquals(bins, prior.bins))
            Total = prior.Total;
        else
        {
            SequentialFallback = !TrySum(out decimal result);
            Total = SequentialFallback ? Pricing.Total(order) : result;
        }
    }

    private struct Bin
    {
        // Each side <= (2^31 - 1) * (2^96 - 1), even for a temporarily unsafe sum.
        public UInt128 Positive, Negative;
        public int Count, NegativeZeros;
    }

    private struct Work(Bin[] table) : IChanges
    {
        public Bin[] Table = table;
        public int Compared, Projected;

        public void Compare(Line before, Line after)
        {
            Compared++;
            if (Pricing.Equivalent(before, after)) return;
            if (Projected == 0) Table = (Bin[])Table.Clone();
            Apply(before, false);
            Apply(after, true);
        }

        public void Apply(Line item, bool add)
        {
            decimal term = Pricing.Project(item).Value;
            // Full replacement can project twice the input length. FoldStats uses Int32.
            if (Projected < int.MaxValue) Projected++;
            Span<int> bits = stackalloc int[4];
            decimal.GetBits(term, bits);
            UInt128 magnitude = unchecked((UInt128)(uint)bits[0] |
                ((UInt128)(uint)bits[1] << 32) | ((UInt128)(uint)bits[2] << 64));
            ref var bin = ref Table[term.Scale];
            bool negative = decimal.IsNegative(term);
            ref var side = ref (negative ? ref bin.Negative : ref bin.Positive);
            side = add ? side + magnitude : side - magnitude;
            bin.Count += add ? 1 : -1; // Even 0.000m contributes a scale.
            if (negative && magnitude == 0) bin.NegativeZeros += add ? 1 : -1;
        }
    }

    private bool TrySum(out decimal value)
    {
        value = default;
        int scale = bins.Length - 1;
        while (scale > 0 && bins[scale].Count == 0) scale--;
        UInt128 max = ((UInt128)1 << 96) - 1;
        UInt128 p = 0, n = 0;
        for (int i = 0; i <= scale; i++)
        {
            // Previous accumulator fits 96 bits. 10 * it plus one bin fits 128.
            p = p * 10 + bins[i].Positive;
            n = n * 10 + bins[i].Negative;
            if (p > max || n > max) return false;
        }
        // At the largest scale, every prefix lies in [-n, p]. No addition
        // can lose digits. Cancellation to zero can still expose input order.
        if (p == n && (p != 0 || bins[scale].NegativeZeros != 0)) return false;
        UInt128 m = p >= n ? p - n : n - p;
        value = unchecked(new decimal((int)m, (int)(m >> 32), (int)(m >> 64), p < n, (byte)scale));
        return true;
    }
}
