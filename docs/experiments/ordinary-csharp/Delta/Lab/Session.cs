using System.Collections.Immutable;

// Only a successful BCL update can mint evidence of a replacement.
internal readonly struct Edit
{
    internal readonly ImmutableList<Line> Before, After;
    internal readonly int Index;
    private Edit(ImmutableList<Line> rows, int i, Line value) =>
        (Before,After,Index) = (rows,rows.SetItem(i,value),i);
    internal static Edit Replace(ImmutableList<Line> rows, int i, Line value) => new(rows,i,value);
}

// A synchronous scope retains at most one root per accepted query and the
// previous edit pair. Dispose on the opening thread releases all roots.
internal sealed partial class Session : IDisposable
{
    [ThreadStatic] private static Session? active;
    internal static Session? Current => active;
    private Edit last;
    internal int Captures, Hits, Deltas;

    public Session()
    {
        if (active != null) throw new InvalidOperationException("Nested optimization session");
        active = this;
    }

    internal static ImmutableList<Line> Replace(ImmutableList<Line> rows, int i, Line value)
    {
        if (active is not { } s) return rows.SetItem(i,value);
        s.last = Edit.Replace(rows,i,value);
        return s.last.After;
    }

    internal T Read<T>(ImmutableList<Line> rows, ref Index<T>? slot,
        Func<ImmutableList<Line>,Index<T>> capture) where T : unmanaged
    {
        Index<T> next;
        if (slot is { } cached && ReferenceEquals(cached.Rows,rows))
        {
            Hits++;
            next = cached;
        }
        else if (slot is { } old && ReferenceEquals(old.Rows,last.Before) && ReferenceEquals(rows,last.After))
        {
            Deltas++;
            next = old.Apply(last);
        }
        else
        {
            Captures++;
            next = capture(rows);
        }
        slot = next;
        return next.Value;
    }

    public void Dispose()
    {
        if (active != this) throw new InvalidOperationException("Dispose on the opening thread");
        active = null;
        Clear();
        last = default;
    }
}
