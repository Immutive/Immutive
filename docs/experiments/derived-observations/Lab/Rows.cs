using System.Collections.Immutable;

// Persistent rows. The root array is kept only as page slices. A replacement
// copies at most PageSize items and the search path to one page, never all rows.
internal sealed class Rows<T>
{
    const int PageSize = 256;
    private readonly ImmutableList<ReadOnlyMemory<T>> pages;
    public int Count { get; }
    private Rows(ImmutableList<ReadOnlyMemory<T>> pages, int count) => (this.pages, Count) = (pages, count);

    public static Rows<T> From(ImmutableArray<T> rows)
    {
        if (rows.IsDefaultOrEmpty) return new([], 0);
        var parts = ImmutableList.CreateBuilder<ReadOnlyMemory<T>>();
        var rest = rows.AsMemory();
        while (!rest.IsEmpty)
        {
            int size = Math.Min(rest.Length, PageSize);
            parts.Add(rest[..size]);
            rest = rest[size..];
        }
        return new(parts.ToImmutable(), rows.Length);
    }

    public T this[int i] => (uint)i < Count ? pages[i / PageSize].Span[i % PageSize] :
        throw new ArgumentOutOfRangeException(nameof(i));

    public Rows<T> Set(int i, T value)
    {
        if ((uint)i >= Count) throw new ArgumentOutOfRangeException(nameof(i));
        var copy = pages[i / PageSize].ToArray();
        copy[i % PageSize] = value;
        return new(pages.SetItem(i / PageSize, copy), Count);
    }

    internal int FirstMatch(int start, Query<T> query)
    {
        if (start == Count) return Count;
        int index = start;
        for (int p = start / PageSize; p < pages.Count; p++)
        {
            var span = pages[p].Span[(index % PageSize)..];
            foreach (var value in span)
            {
                if (query.Hit(query.Code(value)) != 0) return index;
                index++;
            }
        }
        return Count;
    }

    // A contiguous scan streams the leaves instead of doing a tree lookup per row.
    public IEnumerable<ReadOnlyMemory<T>> Pages => pages;
}
