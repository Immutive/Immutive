using System.Collections;
using System.Runtime.CompilerServices;
using Immutive.ValueCollections;

internal static class Interop
{
    // Simulate an external implementer making an unchecked claim about its input.
    private interface IValueSortedSequence<T> : IValueSequence<T>, IReadOnlyList<T>
    {
        IComparer<T> OrderingComparer { get; }
    }

    private sealed class External(int[] items) : IValueSortedSequence<int>
    {
        public IComparer<int> OrderingComparer => Comparer<int>.Default;
        public IEqualityComparer<int> ElementComparer => EqualityComparer<int>.Default;
        public int Count => 0; // intentionally inconsistent with enumeration
        public int this[int i] => items[i];
        public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)items).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public static void Run()
    {
        int checks = 0;
        void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string label = "")
        {
            if (!ok) throw new InvalidOperationException(label);
            checks++;
        }
        void Reject(Action invalid)
        {
            try { invalid(); }
            catch (ArgumentException) { checks++; return; }
            throw new InvalidOperationException("Expected rejection");
        }

        int[] source = [3, 1, 2];
        IValueSortedSequence<int> claim = new External(source);
        Reject(() => ValueSortedSequence<int>.FromSorted(claim));
        Array.Sort(source);
        var validated = ValueSortedSequence<int>.FromSorted(claim);
        source[0] = 8;
        Require(validated.Count == 3 && validated[0] == 1);

        var generated = ValueSortedSequence.Progression(1, 1, 3);
        var stored = ValueSortedSequence<int>.FromSorted([0, 1, 2, 3, 4]).Slice(1, 3);
        Require(validated.Equals(generated) && generated.Equals(stored) && validated.Equals(stored));
        Require(stored.Equals((object)generated) && generated.Equals((object)stored));
        Require(generated.GetHashCode() == stored.GetHashCode());
        Require(new HashSet<ValueSortedSequence<int>> { validated, stored, generated }.Count == 1);
        Require(!stored.Equals(generated.SetItem(1, 1)));
        var array = stored.ToValueArray();
        Require(!array.Equals((object)stored) && !stored.Equals((object)array));
        Require(array.Equals(generated.ToValueList()));
        Require(!stored.Equals((object)new ValueSortedSet<int>(array)));
        Require(stored.Equals(stored));
        Require(!generated.Equals(stored.SetItem(1, 1)));
        var enumerator = ((IEnumerable)stored).GetEnumerator();
        Require(enumerator.MoveNext() && (int)enumerator.Current == 1);
        (enumerator as IDisposable)?.Dispose();
        Reject(() => ValueSortedSequence<int>.FromSorted(stored, Comparer<int>.Create((a, b) => b.CompareTo(a))));
        Require(ReferenceEquals(stored, ValueSortedSequence<int>.FromSorted(stored, stored.OrderingComparer)));
        Require(!stored.Equals(null));
        Require(ReferenceEquals(generated, ValueSortedSequence<int>.FromSorted(generated)));
        var asc = ValueSortedSequence.Progression(5, 1, 1);
        var desc = ValueSortedSequence.Progression(5, -1, 1);
        Require(asc.LowerBound(6) == 1 && desc.LowerBound(6) == 0 && !asc.Equals(desc));
        Require(!asc.Equals(ValueSortedSequence<int>.FromSorted([5], Comparer<int>.Create((a, b) => a.CompareTo(b)))));
        Require(asc.Equals(ValueSortedSequence.Progression(5, 7, 1)));
        Require(!generated.Equals(ValueSortedSequence.Progression(1, 2, 3)));
        Require(!generated.Equals(ValueSortedSequence.Progression(0, 1, 3)));
        Require(generated.Slice(0, 0).Equals(ValueSortedSequence.Progression(999, 7, 0)));
        Require(!asc.Slice(0, 0).Equals(desc.Slice(0, 0)));

        var ignore = StringComparer.OrdinalIgnoreCase;
        var input = new ValueArray<string>(["a", "B"], ignore);
        var singleton = new ValueArray<string>(["A"], ignore);
        try
        {
            var implicitOrder = ValueSortedSequence<string>.FromSorted(singleton);
            throw new InvalidOperationException($"Expected explicit order. Binary={implicitOrder.Contains("a")}, sequence={((IValueSequence<string>)implicitOrder).Contains("a")}");
        }
        catch (NotSupportedException) { checks++; }
        Require(ValueSortedSequence<string>.FromSorted(singleton, ignore).Contains("a"));
        var catalog = ValueSortedSequence<string>.FromSorted(input, ignore);
        Require(ReferenceEquals(catalog.ElementComparer, ignore));
        Require(ReferenceEquals(ValueSortedSequence<string>.FromSorted(catalog, ignore, StringComparer.Ordinal).ElementComparer,
            StringComparer.Ordinal));
        Require(ReferenceEquals(ValueSortedSequence<string>.FromSorted(catalog), catalog));
        Require(catalog.Contains("A") && !catalog.Contains("C"));
        var differentlyCased = catalog.SetItem(0, "A");
        Require(catalog.Equals(differentlyCased) && differentlyCased[0] == "A" && catalog[0] == "a");
        Require(catalog.GetHashCode() == differentlyCased.GetHashCode());
        Require(!catalog.Equals(ValueSortedSequence<string>.FromSorted(["a", "B"], ignore, StringComparer.Ordinal)));
        Require(ReferenceEquals(catalog.ToValueList().ElementComparer, ignore));
        foreach (var kind in new[] { ValueListStorage.Persistent, ValueListStorage.Array })
        {
            var builder = new ValueListBuilder<string>(catalog, kind);
            var frozen = builder.Build();
            builder[0] = "Z";
            Require(ReferenceEquals(frozen.ElementComparer, ignore) && frozen[0] == "a");
            Reject(() => ValueSortedSequence<string>.FromSorted(builder.Build(), ignore));
        }
        Require(ReferenceEquals(ValueSortedSequence<string>.FromSorted(["Z", "a"]).OrderingComparer, StringComparer.Ordinal));
        Reject(() => ValueSortedSequence<string>.FromSorted(["A", "a"], ignore, StringComparer.Ordinal));
        Reject(() => ValueSortedSequence<string>.FromSorted(["A", "a"], StringComparer.Ordinal, ignore));
        Reject(() => ValueSortedSequence<string>.FromSorted(["A"], ignore, StringComparer.Ordinal).LowerBound("a"));
        // Generic sorting follows .NET ordering. Numeric validity is a separate policy.
        var doubles = ValueSortedSequence<double>.FromSorted([double.NaN, -0d, +0d, double.PositiveInfinity]);
        Require(doubles.UpperBound(0) - doubles.LowerBound(0) == 2 && doubles.LowerBound(double.NaN) == 0);
        Console.WriteLine($"Interop: {checks} checks");
    }
}
