namespace Immutive.ValueCollections;

internal static class Sorting<T>
{
    // Ordinal strings, not ambient culture. Other types must provide a total
    // ordering whose zero equivalence is exactly EqualityComparer<T>.Default.
    internal static readonly IComparer<T> Default = typeof(T) == typeof(string)
        ? (IComparer<T>)(object)StringComparer.Ordinal : Comparer<T>.Default;

    // For nondefault equality, the caller must supply an ordering whose zero
    // equivalence matches that policy. This cannot be proven for arbitrary delegates.
    internal static IComparer<T> Resolve(IComparer<T>? ordering, IEqualityComparer<T> equality)
        => ordering ?? (ReferenceEquals(equality, EqualityComparer<T>.Default)
            ? Default : throw new NotSupportedException("Custom equality requires an explicit compatible ordering comparer."));

    internal static void RequireSame(T candidate, T existing, IEqualityComparer<T>? equality = null)
    {
        if (!(equality ?? EqualityComparer<T>.Default).Equals(candidate, existing))
            throw new ArgumentException("The ordering compares distinct values as equal. Supply a compatible ordering/equality pair or use hash storage.");
    }
}
