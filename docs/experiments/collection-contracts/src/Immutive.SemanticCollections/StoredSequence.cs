namespace Immutive.SemanticCollections;

/// <summary>A validated snapshot of ordered values, with no spacing assumption.</summary>
public sealed class StoredSequence : SortedSequence
{
    private readonly double[] data;
    private readonly int offset;

    /// <summary>Whether the sequence permits equal adjacent values on construction and updates.</summary>
    public bool AllowDuplicates { get; }

    /// <summary>Copies first, then checks finiteness and order. Never sorts or rounds the input.</summary>
    public static StoredSequence Copy(ReadOnlySpan<double> values, bool descending = false, bool allowDuplicates = false) =>
        new(values, descending, allowDuplicates);

    private StoredSequence(ReadOnlySpan<double> values, bool descending, bool allowDuplicates)
        : base(values.Length, descending)
    {
        data = values.ToArray();
        AllowDuplicates = allowDuplicates;
        for (int i = 0; i < Count; i++)
        {
            Finite(data[i], nameof(values));
            if (i > 0) CheckPair(data[i - 1], data[i], nameof(values));
        }
    }

    private StoredSequence(StoredSequence source, int start, int count) : base(count, source.Descending)
    {
        source.CheckSlice(start, count);
        data = source.data;
        offset = source.offset + start;
        AllowDuplicates = source.AllowDuplicates;
    }

    // Every unchanged pair was already checked by the source.
    internal StoredSequence(SortedSequence source, int index, double value) : base(source.Count, source.Descending)
    {
        AllowDuplicates = source is StoredSequence { AllowDuplicates: true };
        if (index > 0) CheckPair(source[index - 1], value, nameof(value));
        if (index + 1 < Count) CheckPair(value, source[index + 1], nameof(value));
        data = source.ToArray();
        data[index] = value;
    }

    private void CheckPair(double left, double right, string parameter)
    {
        if (Before(right, left) || (!AllowDuplicates && left == right))
            throw new ArgumentException("Values must follow the declared order and duplicate policy.", parameter);
    }

    private protected override double Read(int index) => data[offset + index];

    /// <inheritdoc/>
    public override double[] ToArray() => data.AsSpan(offset, Count).ToArray();

    /// <summary>Shares the backing array, including elements outside this slice.</summary>
    public override StoredSequence Slice(int start, int count) => new(this, start, count);
}
