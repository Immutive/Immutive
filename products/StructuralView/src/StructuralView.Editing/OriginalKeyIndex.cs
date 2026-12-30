using System.Collections.Immutable;

namespace Immutive.StructuralView.Editing;

// One entry per draft, never copied into history or retained by individual fields.
// Identity is the immutable backing array AND the selector, not the table name or model equality.
internal sealed class OriginalKeyIndex<T>
{
    private readonly ImmutableArray<T> source;
    private readonly Func<T, int> selector;
    private readonly int first;
    private readonly int width;
    private readonly bool consecutive;
    private volatile short[]? positions;

    internal bool Matches(ImmutableArray<T> rows, Func<T, int> key) =>
        source.Equals(rows) && ReferenceEquals(selector, key);

    // Read each key exactly once in order. A duplicate of the requested key can precede a
    // null row. Only a successful scan may publish the range or allow later reads to skip it.
    internal OriginalKeyIndex(ImmutableArray<T> source, Func<T, int> selector, int requested, out int? match)
    {
        this.source = source;
        this.selector = selector;
        match = null;
        int min = int.MaxValue, max = int.MinValue;
        consecutive = true;
        for (int i = 0; i < source.Length; i++)
        {
            int key = selector(source[i]);
            min = Math.Min(min, key);
            max = Math.Max(max, key);
            if ((long)key - min != i) consecutive = false;
            if (key != requested) continue;
            if (match.HasValue) throw new InvalidOperationException("Duplicate row key");
            match = i;
        }
        first = min;
        long span = (long)max - min + 1;
        if (span <= 16_384 && span <= 8 * source.Length) width = (int)span;
    }

    internal bool TryLookup(int key, out int? match)
    {
        match = null;
        if (width == 0) return false;
        long offset = (long)key - first;
        if (offset < 0 || offset >= width) return true;
        if (consecutive)
        {
            match = (int)offset;
            return true;
        }
        // Racing readers may build equivalent arrays. Publish only the completed map.
        var map = positions ??= Build();
        int slot = map[offset];
        if (slot < 0) throw new InvalidOperationException("Duplicate row key");
        if (slot > 0) match = slot - 1;
        return true;
    }

    private short[] Build()
    {
        // IndexedRows admits at most 8,192 originals. Zero means absent and -1 means duplicate.
        var map = new short[width];
        for (int i = 0; i < source.Length; i++)
        {
            ref short slot = ref map[selector(source[i]) - first];
            slot = slot == 0 ? checked((short)(i + 1)) : (short)-1;
        }
        return map;
    }
}
