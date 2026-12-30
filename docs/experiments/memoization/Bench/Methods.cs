using System.Runtime.CompilerServices;
using Interning;
using MemoStudy;

internal readonly record struct Projection(int Score, string? Preview);
internal sealed record Box(Projection Result);

// The optional field is reserved in every arm. Only the field arm writes it.
// It is deliberately invisible to hashing, equality and the projection.
internal sealed class Row(string text) : IInternable<Row>
{
    public string Text { get; } = text;
    private Box? saved;

    public Projection Field(Func<Row, Projection> compute)
    {
        var hit = Volatile.Read(ref saved);
        if (hit != null) return hit.Result;
        var next = new Box(compute(this));
        return (Interlocked.CompareExchange(ref saved, next, null) ?? next).Result;
    }

    public static Row Normalize(InterningContext context, Row row) =>
        context.GetOrAdd<Row, Key>(new(row));

    private readonly struct Key(Row row) : IKey<Row>
    {
        public int Hash => Contents.Instance.GetHashCode(row);
        public bool Matches(Row value) => Contents.Instance.Equals(value, row);
        public Row Build() => row;
    }

    public sealed class Contents : IEqualityComparer<Row>
    {
        public static readonly Contents Instance = new();
        public bool Equals(Row? x, Row? y) => x?.Text == y?.Text;
        public int GetHashCode(Row obj) => obj.Text.GetHashCode(StringComparison.Ordinal);
    }
}

// Specialised implementation with same-thread recursion guard, duplicate
// evaluation on races, success-only publication, identity and key lifetime.
internal sealed class Hand
{
    [ThreadStatic] private static List<(Hand, Row)>? pending;
    private readonly ConditionalWeakTable<Row, Box> table = new();
    private readonly ConditionalWeakTable<Row, Box>.CreateValueCallback create;
    private readonly Work work;

    public Hand(Work work)
    {
        this.work = work;
        create = Build;
    }

    private Box Build(Row row)
    {
        var stack = pending ??= new();
        stack.Add((this, row));
        try { return new(work.Compute(row)); }
        finally { stack.RemoveAt(stack.Count - 1); }
    }

    public Projection Get(Row row)
    {
        if (pending is { Count: > 0 } stack)
            foreach (var (owner, key) in stack)
                if (owner == this && key == row) throw new InvalidOperationException();
        return table.GetValue(row, create).Result;
    }
}

internal enum Arm { Direct, Field, Cwt, Lazy, Hand, Identity, Value128, Strong, Weak }

internal static class Methods
{
    public static Func<Row, Projection> Create(Arm arm, Work work) => arm switch
    {
        Arm.Direct => work.Compute,
        Arm.Field => Embedded(work.Compute),
        Arm.Cwt => Standard(work.Compute),
        Arm.Lazy => SingleFlight(work.Compute),
        Arm.Hand => new Hand(work).Get,
        Arm.Identity => Memoization.ByIdentity<Row, Projection>(work.Compute).Get,
        Arm.Value128 => Memoization.ByValue<Row, Projection>(work.Compute, Row.Contents.Instance, 128).Get,
        Arm.Strong => Canonical(work.Compute, InterningContext.CreateStrong()),
        Arm.Weak => Canonical(work.Compute, InterningContext.CreateWeak()),
        _ => throw new ArgumentOutOfRangeException(nameof(arm))
    };

    private static Func<Row, Projection> Embedded(Func<Row, Projection> compute) =>
        row => row.Field(compute);

    private static Func<Row, Projection> Standard(Func<Row, Projection> compute)
    {
        var table = new ConditionalWeakTable<Row, Box>();
        ConditionalWeakTable<Row, Box>.CreateValueCallback build = key => new(compute(key));
        return row => table.GetValue(row, build).Result;
    }

    private static Func<Row, Projection> SingleFlight(Func<Row, Projection> compute)
    {
        var table = new ConditionalWeakTable<Row, Lazy<Projection>>();
        ConditionalWeakTable<Row, Lazy<Projection>>.CreateValueCallback build =
            key => new(() => compute(key), LazyThreadSafetyMode.ExecutionAndPublication);
        return row => table.GetValue(row, build).Value;
    }

    private static Func<Row, Projection> Canonical(Func<Row, Projection> compute, InterningContext pool)
    {
        var table = new ConditionalWeakTable<Row, Box>();
        ConditionalWeakTable<Row, Box>.CreateValueCallback build = key => new(compute(key));
        return row => table.GetValue(pool.Intern(row), build).Result;
    }
}
