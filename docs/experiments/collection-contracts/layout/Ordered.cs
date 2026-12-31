using Immutive.Collections;

namespace Study;

public sealed class Ordered : ISortedSequence<string>
{
    private readonly string[] items;

    public Ordered(IEnumerable<string> input)
    {
        items = input.ToArray();
        for (int i = 1; i < items.Length; ++i)
            if (OrderingComparer.Compare(items[i-1], items[i]) > 0)
                throw new ArgumentException(nameof(input));
    }

    public IComparer<string> OrderingComparer => StringComparer.Ordinal;
    public int Count => items.Length;
    public string this[int index] => items[index];
    public int LowerBound(string key) => items.TakeWhile(v => OrderingComparer.Compare(v, key) < 0).Count();
    public int UpperBound(string key) => items.TakeWhile(v => OrderingComparer.Compare(v, key) <= 0).Count();
#if MAJOR
    public bool ContainsKey(string key) => UpperBound(key) > LowerBound(key);
#endif
    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)items).GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
