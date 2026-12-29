// Derivation is valid for independent rows. Total length is always known.
// No count is stored for a question outside the chosen basis.
internal sealed partial class Plan<T>
{
    public Schema<T> Schema { get; }
    public Basis Counts { get; }
    public PositionPlan? Positions { get; }
    private readonly int[] keys, requested;
    private readonly Formula?[] formulas;
    private readonly int keyMask, firstMask;

    public Plan(Schema<T> schema, Condition<T>[] count, Condition<T>[] first, bool share = true, bool trackGroups = false)
    {
        Schema = schema;
        var ids = count.Select(Id).Distinct().ToArray();
        requested = ids;
        var order = first.Select(Id).Distinct().ToArray();
        Counts = new(schema.Signatures, ids);
        keys = Counts.Keys;
        keyMask = keys.Aggregate(0, (m, b) => m | (1 << b));
        firstMask = order.Aggregate(0, (m, b) => m | (1 << b));
        if (order.Length != 0) Positions = new(schema.Signatures, order, share, trackGroups);
        formulas = Enumerable.Range(0, schema.Names.Length).Select(Counts.Derive).ToArray();
    }

    private int Id(Condition<T> condition) =>
        condition.Owner == Schema && (uint)condition.Id < Schema.Names.Length ? condition.Id :
            throw new ArgumentException("Question belongs to a different schema.");

    public string? Explain(Condition<T> target) => formulas[Id(target)]?.Describe(Schema.Names);

    public Snapshot Capture(ReadOnlySpan<T> source)
    {
        // Rows are value types of scalars. Defensive copy into a persistent tree.
        var data = Source<T>.Copy(source);
        var counts = new int[keys.Length];
        int[]? masks = Positions == null ? null : new int[source.Length];
        int[]? totals = Positions is { TrackGroups: true } ? new int[Positions.Classes] : null;
        int offset = 0;
        data.Visit(item =>
        {
            int mask = Schema.Classify(item);
            if (masks != null) masks[offset++] = mask;
            if (totals != null) totals[Positions!.Group(mask)]++;
            for (int j = 0; j < keys.Length; j++) counts[j] += (mask >> keys[j]) & 1;
        });
        return new(this, data, counts, masks == null ? null : Positions!.Build(masks), totals);
    }

    internal sealed class Snapshot
    {
        private readonly Plan<T> plan;
        private readonly Source<T> data;
        private readonly int[] counts;
        private readonly Positions? index;
        private readonly int[]? totals;
        internal Snapshot(Plan<T> plan, Source<T> data, int[] counts, Positions? index, int[]? totals) =>
            (this.plan, this.data, this.counts, this.index, this.totals) = (plan, data, counts, index, totals);
        public Answer Ask(Probe probe, Action<int>? trace = null) => probe.Read(plan, data, counts, index, totals, trace);
        public Decision AtLeast(Threshold threshold, int k, Action<int>? trace = null) =>
            threshold.Read(Detach(), data, index, k, trace);

        public AnswerData Detach() => new(plan, Length, counts, index);
        // Keep the user's named facts even if a smaller basis stores their values.
        public Observation Observe(Condition<T> target, int atLeast) =>
            new(plan, plan.Id(target), atLeast, Length, plan.requested);
        public int Length => data.Length;
        public T this[int i] => data[i];
        public long Payload => (counts.Length + (totals?.Length ?? 0)) * sizeof(int) + (index?.PayloadBytes ?? 0);
        public int? Count(Condition<T> target) => plan.formulas[plan.Id(target)]?.Evaluate(Length, counts);
        public int First(Condition<T> target) => index?.First(plan.Id(target)) ??
            throw new InvalidOperationException("No first-position query was requested.");
        public bool SharesCounts(Snapshot other) => ReferenceEquals(counts, other.counts);
        public bool SharesIndex(Snapshot other) => ReferenceEquals(index, other.index);

        public Snapshot Set(int i, T replacement)
        {
            T old = data[i]; // the caller cannot supply a stale old mask
            if (EqualityComparer<T>.Default.Equals(old, replacement)) return this;
            int before = plan.Schema.Classify(old), after = plan.Schema.Classify(replacement);
            int changed = before ^ after;
            var updated = counts;
            if ((changed & plan.keyMask) != 0)
            {
                updated = (int[])counts.Clone();
                for (int j = 0; j < plan.keys.Length; j++)
                {
                    int bit = plan.keys[j];
                    updated[j] += ((after >> bit) & 1) - ((before >> bit) & 1);
                }
            }
            var next = (changed & plan.firstMask) == 0 ? index : index!.Set(i, after);
            var frequencies = totals;
            if (totals != null && next != index)
            {
                frequencies = (int[])totals.Clone();
                frequencies[plan.Positions!.Group(before)]--;
                frequencies[plan.Positions.Group(after)]++;
            }
            return new(plan, data.Set(i, replacement), updated, next, frequencies);
        }
    }
}

// Independent of the observations. Unobserved changes are still committed here.
internal sealed class Source<T>
{
    private readonly T[]? page;
    private readonly Source<T>? left, right;
    public int Length { get; }
    private Source(T[] page) => (this.page, Length) = (page, page.Length);
    private Source(Source<T> left, Source<T> right) =>
        (this.left, this.right, Length) = (left, right, left.Length + right.Length);
    public static Source<T> Copy(ReadOnlySpan<T> rows)
    {
        int cut = rows.Length / 2;
        return rows.Length <= 64 ? new(rows.ToArray()) : new(Copy(rows[..cut]), Copy(rows[cut..]));
    }
    public void Visit(Action<T> take)
    {
        if (page != null) { foreach (var item in page) take(item); }
        else { left!.Visit(take); right!.Visit(take); }
    }
    public T this[int i] => page != null ? page[i] : i < left!.Length ? left[i] : right![i - left.Length];
    public Source<T> Set(int i, T item)
    {
        if (page == null) return i < left!.Length ? new(left.Set(i, item), right!) :
            new(left, right!.Set(i - left.Length, item));
        var copy = (T[])page.Clone();
        copy[i] = item;
        return new(copy);
    }
}
