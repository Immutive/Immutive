using System.Collections.Immutable;
using System.Numerics;

enum Proof { Prefix, Signed, Both }
enum Kind { Set, Insert, Delete }
enum Route { Unknown, Repeat, Delta, Uncertain }

// The fields are a superset for the three trials. Only Both needs all four bounds.
readonly record struct Bounds<T>(T Sum, T Min, T Max, Int128 Negative, Int128 Positive)
    where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
{
    public static Bounds<T> Read(IImmutableList<T> rows, Proof mode)
    {
        T sum = T.Zero, min = T.Zero, max = T.Zero;
        Int128 neg = 0, pos = 0;
        foreach (var item in rows)
        {
            sum = checked(sum + item);
            if (mode != Proof.Signed)
            {
                min = T.Min(min, sum);
                max = T.Max(max, sum);
            }
            if (mode != Proof.Prefix)
            {
                if (item < T.Zero) neg += Int128.CreateChecked(item);
                else pos += Int128.CreateChecked(item);
            }
        }
        return new(sum, min, max, neg, pos);
    }

    // Inputs are Int32 or Int64. Even Int32.MaxValue items cannot exhaust Int128.
    public bool TryChange(T oldValue, T newValue, Proof mode, out Bounds<T> next)
    {
        var before = Int128.CreateChecked(oldValue);
        var after = Int128.CreateChecked(newValue);
        var delta = after - before;
        Int128 neg = 0, pos = 0;
        if (mode != Proof.Prefix)
        {
            neg = Negative - Int128.Min(before, 0) + Int128.Min(after, 0);
            pos = Positive - Int128.Max(before, 0) + Int128.Max(after, 0);
        }
        Int128 lo = neg, hi = pos;
        if (mode != Proof.Signed)
        {
            lo = Int128.CreateChecked(Min) + Int128.Min(delta, 0);
            hi = Int128.CreateChecked(Max) + Int128.Max(delta, 0);
            if (mode == Proof.Both)
            {
                lo = Int128.Max(lo, neg);
                hi = Int128.Min(hi, pos);
            }
        }
        if (lo < Int128.CreateChecked(T.MinValue) || hi > Int128.CreateChecked(T.MaxValue))
        {
            next = default;
            return false;
        }
        next = new(T.CreateChecked(Int128.CreateChecked(Sum) + delta),
            T.CreateChecked(lo), T.CreateChecked(hi), neg, pos);
        return true;
    }
}

// Single-threaded probe. Only the two concrete tree implementations used in Program are tested.
// An edit and its observation are one operation here. No caller-supplied provenance is trusted.
sealed class Cursor<T>(Proof mode) where T : unmanaged, IBinaryInteger<T>, IMinMaxValue<T>
{
    readonly WeakReference<IImmutableList<T>> source = new(null!);
    Bounds<T> last;
    public Route Route { get; private set; }
    bool Matches(IImmutableList<T> rows) =>
        source.TryGetTarget(out var previous) && ReferenceEquals(rows, previous);

    T Save(IImmutableList<T> rows, Bounds<T> state, Route path)
    {
        last = state;
        source.SetTarget(rows);
        Route = path;
        return state.Sum;
    }

    public T Observe(IImmutableList<T> rows)
    {
        if (Matches(rows)) return Save(rows, last, Route.Repeat);
        return Save(rows, Bounds<T>.Read(rows, mode), Route.Unknown);
    }

    public IImmutableList<T> Edit(IImmutableList<T> rows, Kind kind, int index, T value, out T sum)
    {
        var next = kind switch
        {
            Kind.Set => rows.SetItem(index, value),
            Kind.Insert => rows.Insert(index, value),
            Kind.Delete => rows.RemoveAt(index),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        if (!Matches(rows))
            sum = Save(next, Bounds<T>.Read(next, mode), Route.Unknown);
        else if (last.TryChange(kind == Kind.Insert ? T.Zero : rows[index],
            kind == Kind.Delete ? T.Zero : value, mode, out var updated))
            sum = Save(next, updated, Route.Delta);
        else
            sum = Save(next, Bounds<T>.Read(next, mode), Route.Uncertain);
        return next;
    }
}
