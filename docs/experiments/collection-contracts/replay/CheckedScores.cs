using System.Collections;
using Immutive.Collections;
using Immutive.ValueCollections;

// Application-owned adapter. Reuse a trusted, immutable ValueArray<int> without copying.
// The ordering of scores is independent of the source's element equality comparer.
internal sealed class CheckedScores : ISortedSequence<int>
{
    private readonly ValueArray<int> scores;
    public CheckedScores(ValueArray<int> scores)
    {
        for (int i = 1; i < scores.Count; i++)
            if (scores[i - 1] < scores[i]) throw new ArgumentException(nameof(scores));
        this.scores = scores;
    }
    public int Count => scores.Count;
    public int this[int index] => scores[index];
    public IComparer<int> OrderingComparer { get; } = Comparer<int>.Create((x, y) => y.CompareTo(x));
    public int LowerBound(int key) => Bound(key, false);
    public int UpperBound(int key) => Bound(key, true);
    private int Bound(int key, bool upper)
    {
        int lo = 0, hi = Count;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            int cmp = OrderingComparer.Compare(scores[mid], key);
            if (upper ? cmp <= 0 : cmp < 0) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
    public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)scores).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
