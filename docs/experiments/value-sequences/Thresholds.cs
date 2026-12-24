using Sorted = ValueSortedSequence<int>;

// Exact integer input. Keep scalar locals only; the caller must not mutate the array
// during the read. Failure to recognize a formula never proves validity.
internal static class RegularInput
{
    public static bool TryRead(ReadOnlySpan<int> input, out int start, out int step)
    {
        start = step = 0;
        if (input.Length < 2) return false;
        start = input[0];
        int previous = input[1];
        if (start < 0 || previous <= start) return false;
        step = previous - start;
        // A mismatched endpoint rejects the shortcut. A match still requires every interior item.
        if (input[^1] != start + (long)step * (input.Length - 1)) return false;
        for (int i = 2; i < input.Length - 1; i++)
        {
            int current = input[i];
            if ((long)current - previous != step) return false;
            previous = current;
        }
        return true;
    }
}

// A consumer needs unique nonnegative cutoffs in ascending numeric order.
// Exact spacing is an optional representation, never a precondition for callers.
internal sealed class Thresholds
{
    private readonly NonNegativeValues checkedValues;
    public Sorted Values => checkedValues.Values;
    private Thresholds(NonNegativeValues values) => checkedValues = values;

    public static Thresholds FromInput(int[] input)
    {
        if (RegularInput.TryRead(input, out int start, out int step))
            return new(NonNegativeValues.Check(ValueSortedSequence.Progression(start, step, input.Length)));
        return From(Sorted.FromSorted(input));
    }

    public static Thresholds From(Sorted sorted)
    {
        if (!ReferenceEquals(sorted.OrderingComparer, Comparer<int>.Default) ||
            !ReferenceEquals(sorted.ElementComparer, EqualityComparer<int>.Default))
            throw new ArgumentException("Expected the default numeric order and equality.", nameof(sorted));
        var nonnegative = NonNegativeValues.Check(sorted);
        if (sorted.Count < 2) return new(nonnegative);

        // The difference fits int after the sign and order checks.
        int step = sorted[1] - sorted[0];
        bool regular = true;
        for (int i = 1; i < sorted.Count; i++)
        {
            int gap = sorted[i] - sorted[i - 1];
            if (gap == 0) throw new ArgumentException("Duplicate threshold.", nameof(sorted));
            regular &= gap == step;
        }
        return regular
            ? new(NonNegativeValues.Check(ValueSortedSequence.Progression(sorted[0], step, sorted.Count)))
            : new(nonnegative);
    }

    public Thresholds SetItem(int index, int value)
    {
        if ((uint)index >= (uint)Values.Count) throw new ArgumentOutOfRangeException(nameof(index));
        if ((index > 0 && value == Values[index - 1]) ||
            (index + 1 < Values.Count && value == Values[index + 1]))
            throw new ArgumentException("Duplicate threshold.", nameof(value));
        // The wrapped operation also checks sign and order. An edit may destroy spacing.
        return new(checkedValues.SetItem(index, value));
    }
}
