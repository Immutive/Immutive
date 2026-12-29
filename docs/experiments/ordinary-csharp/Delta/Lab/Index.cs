using System.Collections.Immutable;

// The collection owns the current immutable root. No caller-supplied previous
// value or mutable edit log is trusted. One row function per accepted reduction.
internal readonly struct Index<T> where T : unmanaged
{
    private readonly Func<ImmutableList<Line>, T> original;
    private readonly Func<Line, int>? project;
    private readonly Func<int, T>? finish;
    private readonly long positives, negatives;
    public readonly ImmutableList<Line> Rows;

    internal Index(ImmutableList<Line> rows, Func<ImmutableList<Line>, T> original,
        Func<Line, int>? project = null, Func<int, T>? finish = null)
    {
        (Rows, this.original, this.project, this.finish) = (rows, original, project, finish);
        if (project is null || rows is null) return;
        foreach (var row in rows)
        {
            int amount = project(row);
            if (amount > 0) positives += amount;
            else negatives += amount;
        }
    }

    private Index(in Index<T> source, ImmutableList<Line> rows, long pos, long neg)
    {
        this = source;
        (Rows, positives, negatives) = (rows, pos, neg);
    }

    public bool Recognized => project is not null;
    // The contribution is an Int32 and a list holds at most Int32.MaxValue
    // elements. Its positive and negative parts each fit Int64, including
    // during replacement. Every prefix sum lies between the two bounds.
    public bool CanReuse => Recognized && Rows is not null &&
        positives <= int.MaxValue && negatives >= int.MinValue;

    public T Value => CanReuse ? finish!((int)(positives + negatives)) : original(Rows);

    public Index<T> SetItem(int index, Line next)
    {
        var edit = Edit.Replace(Rows,index,next);
        return Apply(edit);
    }

    internal Index<T> Apply(in Edit edit)
    {
        if (edit.Before == null || !ReferenceEquals(Rows,edit.Before)) throw new InvalidOperationException();
        var rows = edit.After;
        int index = edit.Index;
        if (project is null) return new(this, rows, 0, 0);
        int old = project(Rows[index]);
        int current = project(rows[index]);
        return new(this, rows, positives - Math.Max(old, 0) + Math.Max(current, 0),
            negatives - Math.Min(old, 0) + Math.Min(current, 0));
    }
}

// Alternative for short-circuiting Any / All on a non-null immutable list.
// Retain only a witness, not the exact number of hits. Erasing the first
// witness can require reading the remainder; erasing a later one never does.
internal readonly struct First
{
    private readonly ImmutableList<Line> rows;
    private readonly Predicate<Line> hit;
    private readonly Func<int,bool> finish;
    private readonly int first;

    internal First(ImmutableList<Line> rows, Predicate<Line> hit, Func<int,bool> finish)
    {
        (this.rows, this.hit, this.finish) = (rows, hit, finish);
        first = rows.FindIndex(hit);
    }

    private First(in First source, ImmutableList<Line> next, int index)
    {
        this = source;
        (rows, first) = (next, index);
    }

    public bool Value => finish(first < 0 ? 0 : 1);

    public First SetItem(int index, Line next)
    {
        var updated = rows.SetItem(index, next);
        if (first >= 0 && index > first) return new(this, updated, first);
        if (hit(next)) return new(this, updated, index);
        if (index != first) return new(this, updated, first);
        return new(this, updated, index+1 == updated.Count ? -1 : updated.FindIndex(index+1,hit));
    }
}
