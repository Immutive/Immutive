namespace Immutive.Collections;

// Boundary positions are in the declared ordering, including for equal items.
public interface ISortedSequence<T> : IReadOnlyList<T>
{
    IComparer<T> OrderingComparer { get; }
    int LowerBound(T key);
    int UpperBound(T key);
#if MAJOR
    // In this simulation the implementer must handle one more operation.
    bool ContainsKey(T key);
#endif
}
