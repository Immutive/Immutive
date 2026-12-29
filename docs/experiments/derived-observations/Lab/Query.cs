using System.Collections.Immutable;

internal enum Memory { Answer, Facts, Exact, Margin, First }

internal readonly record struct Bounds(int Min, int Max)
{
    public bool Answers(int? k) => k.HasValue ? Min >= k || Max < k : Min == Max;
    public Bounds Meet(int min, int max)
    {
        var next = new Bounds(Math.Max(Min, min), Math.Min(Max, max));
        if (next.Min > next.Max) throw new InvalidOperationException("Contradictory evidence");
        return next;
    }
}

// Warm plans are bound to one query, one immutable input version and one answer.
// A new query or a new rule always starts a separate observation.
internal sealed class Query<T>(string name, int? threshold, string[] fields, string[] atoms, int[] signatures,
    Func<T,int> classify, Func<T,T,bool> sameInputs, Axis[] axes)
{
    public string Name => name;
    public int? Threshold => threshold;
    public IReadOnlyList<string> Fields { get; } = Array.AsReadOnly(fields);
    public IReadOnlyList<string> Atoms { get; } = Array.AsReadOnly(atoms);
    internal ReadOnlySpan<Axis> Axes => axes;
    internal ReadOnlySpan<int> Signatures => signatures;
    internal int Code(T row) => classify(row);
    internal int Hit(int code) => (code >> atoms.Length) & 1;
    internal bool Same(T before, T after) => sameInputs(before, after);
    private readonly int[] facts = Enumerable.Range(0, atoms.Length).ToArray();

    internal Evidence? Plan(int n)
    {
        if (threshold is null) return null;
        try
        {
            // #350 solves signed conjunctions symbolically. Keep the general
            // finite search bounded. Budget exhaustion cannot prove anything.
            if (n > 8 && Box.TryCreate(signatures, facts, atoms.Length) == null) return null;
            return new Evidence(signatures, facts, atoms.Length, n, threshold.Value, budget: 50_000);
        }
        catch (SearchLimit) { return null; }
    }

    public View<T> Capture(ImmutableArray<T> rows, Memory memory = Memory.First) =>
        Capture(Rows<T>.From(rows), memory);
    public View<T> Capture(Rows<T> rows, Memory memory = Memory.First) => View<T>.Start(this, rows, memory);
}

internal sealed partial class View<T>
{
    readonly Query<T> query;
    readonly int[]? counts;
    readonly Evidence? plan;
    public Rows<T> Rows { get; }
    public Bounds Possible { get; }
    public Memory Mode { get; }
    public int Classified { get; } // old and/or new values of the edited row
    public int Reads { get; }      // other rows consumed on this step
    public string Route { get; }
    public bool Answer => query.Threshold is int k ? Possible.Min >= k : throw new InvalidOperationException("Use Count.");
    public int Count => Possible.Min == Possible.Max ? Possible.Min : throw new InvalidOperationException("Only a range is known.");
    public Evidence.Finding? Marginals => plan?.Explain(counts!);

    private View(Query<T> query, Rows<T> rows, Memory mode, int[]? counts, Evidence? plan,
        Bounds range, int classified, int reads, string route)
    {
        if (!range.Answers(query.Threshold)) throw new InvalidOperationException("Unresolved observation.");
        (this.query, Rows, Mode, this.counts, this.plan, Possible, Classified, Reads, Route) =
            (query, rows, mode, counts, plan, range, classified, reads, route);
    }

    private static void Add(int[] counts, int code, int sign)
    {
        for (int i = 0; i < counts.Length; i++) counts[i] += sign * ((code >> i) & 1);
    }

    internal static View<T> Start(Query<T> query, Rows<T> rows, Memory mode)
    {
        if (mode == Memory.First && query.Threshold == 1) return Seek(query, rows, 0, 0);
        if (mode == Memory.First) mode = Memory.Exact;
        if (query.Threshold == null) mode = Memory.Exact;
        var plan = mode == Memory.Facts ? query.Plan(rows.Count) : null;
        bool fallback = mode == Memory.Facts && plan == null;
        if (fallback) mode = Memory.Exact;
        int[]? counts = plan != null ? new int[query.Atoms.Count] : null;
        int n = rows.Count, seen = 0, hits = 0;
        if (mode != Memory.Answer || n >= query.Threshold)
        {
            foreach (var page in rows.Pages)
            {
                foreach (T row in page.Span)
                {
                    int code = query.Code(row);
                    if (counts != null) Add(counts, code, 1);
                    hits += query.Hit(code);
                    seen++;
                    if (mode == Memory.Answer && (hits >= query.Threshold || hits + (n - seen) < query.Threshold))
                        return new(query, rows, mode, null, null, new(hits, hits + (n - seen)), 0, seen, "短絡評価");
                }
            }
        }
        // Emulate a later question asked of an existing set of marginal counts.
        // Discard the exact joint count. Include building the summaries in the cost.
        var range = new Bounds(hits, hits + (n - seen));
        if (plan != null)
        {
            var (min, max) = plan.Range(counts!, plan.All);
            range = new(min, max);
            if (!range.Answers(query.Threshold))
                range = Refine(query, rows, range, -1, 0, counts, plan, ref seen);
        }
        return new(query, rows, mode, counts, plan, range, 0, seen, fallback ? "探索予算外・全件集計" : "初回");
    }

    public View<T> Set(int index, T value)
    {
        // The budget of a k-of-n decision is the distance to the other side
        // minus one. Spend it without touching either predicate. Never reset it.
        int n = Rows.Count;
        var next = Rows.Set(index, value);
        if (Mode == Memory.First)
        {
            // The first match encodes two facts: all earlier rows are false and
            // this row is true. Nothing later needs classification until it is lost.
            int first = Possible.Max == 0 ? n : n - Possible.Max;
            if (index > first || query.Same(Rows[index], value))
                return new(query, next, Mode, null, null, Possible, 0, 0,
                    index > first ? "先頭の該当行が残る" : "依存しない項目");
            if (query.Hit(query.Code(value)) != 0)
                return new(query, next, Mode, null, null, new(1, n - index), 1, 0, "編集後の行が該当");
            if (index < first)
                return new(query, next, Mode, null, null, Possible, 1, 0, "先頭の位置は同じ");
            return Seek(query, next, index + 1, 1);
        }
        if (Mode == Memory.Margin)
        {
            var spent = new Bounds(Math.Max(0, Possible.Min - 1), Possible.Max < n ? Possible.Max + 1 : n);
            if (spent.Answers(query.Threshold))
                return new(query, next, Mode, null, null, spent, 0, 0, "変更行数だけで確定");
        }

        var old = Rows[index];
        if (query.Same(old, value))
            return new(query, next, Mode, counts, plan, Possible, 0, 0, "依存しない項目");
        int previous = query.Code(old), current = query.Code(value);
        int lost = query.Hit(previous), gained = query.Hit(current);
        int delta = gained - lost;
        // Shift the entire range. A decision is often stable even when the
        // count changes. One known row also bounds the unknown n-1 others.
        var range = new Bounds(Possible.Min + delta, Math.Min(n - 1 + lost, Possible.Max) + delta).Meet(gained, n - 1 + gained);
        int[]? updated = counts;
        if (counts != null && previous != current)
        {
            updated = (int[])counts.Clone();
            Add(updated, previous, -1);
            Add(updated, current, 1);
        }
        string route = delta == 0 ? "該当するかは同じ" : "以前の答えと差分";
        if (!range.Answers(query.Threshold) && plan != null)
        {
            // #350 marginal bounds on the whole new snapshot.
            var (min, max) = plan.Range(updated!, plan.All);
            range = range.Meet(min, max);
            route = "別の集計根拠で確定";
        }
        int reads = 0;
        if (!range.Answers(query.Threshold))
        {
            // #354 remove the known row before bounding the rest.
            range = Refine(query, next, range, index, current, updated, plan, ref reads);
            route = reads == 0 ? "編集した行が根拠" : "残った行を追加確認";
        }
        return new(query, next, Mode, updated, plan, range, 2, reads, route);
    }

    private static View<T> Seek(Query<T> query, Rows<T> rows, int start, int classified)
    {
        int index = rows.FirstMatch(start, query);
        var bounds = index == rows.Count ? new Bounds(0, 0) : new Bounds(1, rows.Count - index);
        return new(query, rows, Memory.First, null, null, bounds, classified,
            index - start + (index == rows.Count ? 0 : 1), start == 0 ? "先頭を検索" : "続きから検索");
    }

    // All intervals enclose the actual count. They need not describe every
    // achievable count. A gap is never interpreted as a witness.
    private static Bounds Refine(Query<T> query, Rows<T> rows, Bounds range, int skip, int edited,
        int[]? totals, Evidence? evidence, ref int reads)
    {
        int known = 0, free = rows.Count;
        var left = totals == null ? null : (int[])totals.Clone();
        void Consume(int code)
        {
            known += query.Hit(code);
            free--;
            if (left != null) Add(left, code, -1);
            if (evidence != null && (evidence.ForLength(free) ?? query.Plan(free)) is { } e)
            {
                var (min, max) = e.Range(left!, e.All);
                range = range.Meet(known + min, known + max);
            }
            else range = range.Meet(known, known + free);
        }
        if (skip >= 0) Consume(edited);
        if (range.Answers(query.Threshold)) return range;
        int i = 0;
        foreach (var page in rows.Pages)
            foreach (T row in page.Span)
            {
                if (i++ == skip) continue;
                Consume(query.Code(row));
                reads++;
                if (range.Answers(query.Threshold)) return range;
            }
        return range;
    }
}
