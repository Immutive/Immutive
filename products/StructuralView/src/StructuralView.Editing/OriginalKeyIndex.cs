using System.Collections.Immutable;

namespace Immutive.StructuralView.Editing;

// One entry per draft, never copied into history or retained by individual fields.
// Identity is the immutable backing array AND the selector, not the table name or model equality.
internal sealed class OriginalKeyIndex<T>(ImmutableArray<T> source, Func<T, int> selector)
{
    private int first;
    // Racing readers may build the same map. Publish its base offset with the completed array.
    private volatile int[]? positions;

    internal bool Matches(ImmutableArray<T> rows, Func<T, int> key) =>
        source.Equals(rows) && ReferenceEquals(selector, key);

    internal bool TryLookup(int key, out int? match)
    {
        match = null;
        positions ??= Build();
        if (positions.Length == 0) return false;
        long offset = (long)key - first;
        if (offset < 0 || offset >= positions.Length) return true;
        int slot = positions[offset];
        if (slot < 0) throw new InvalidOperationException("Duplicate row key");
        if (slot > 0) match = slot - 1;
        return true;
    }

    // Called only after an ordinary search read every key successfully. A duplicate
    // can precede a null row, so building before that scan could change the first exception.
    private int[] Build()
    {
        int min = int.MaxValue, max = int.MinValue;
        foreach (T item in source)
        {
            int key = selector(item);
            min = Math.Min(min, key);
            max = Math.Max(max, key);
        }
        // Avoid unbounded space for sparse IDs and hash collisions on adversarial strides.
        long width = (long)max - min + 1;
        if (width > 16_384 || width > 8 * source.Length) return [];
        first = min;
        var map = new int[width];
        for (int i = 0; i < source.Length; i++)
        {
            ref int slot = ref map[selector(source[i]) - min];
            slot = slot == 0 ? i + 1 : -1;
        }
        return map;
    }
}
