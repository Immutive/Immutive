namespace Immutive.ValueCollections;

internal static class Sorting<T>
{
    // Ordinal strings, not ambient culture. Other types must provide a total
    // ordering whose zero equivalence is exactly EqualityComparer<T>.Default.
    internal static readonly IComparer<T> Default = typeof(T) == typeof(string)
        ? (IComparer<T>)(object)StringComparer.Ordinal : Comparer<T>.Default;

    // Some legacy runtimes hash equal NaNs differently. Keep floating-point
    // membership on one path regardless of where a match occurs in the input.
    // Native integers lack default ordering on older .NET Framework targets.
    private static readonly bool BuiltInElement =
        (typeof(T).IsPrimitive && typeof(T) != typeof(float) && typeof(T) != typeof(double)
            && typeof(T) != typeof(IntPtr) && typeof(T) != typeof(UIntPtr))
        || typeof(T).IsEnum
        || typeof(T) == typeof(string) || typeof(T) == typeof(decimal) || typeof(T) == typeof(Guid)
        || typeof(T) == typeof(TimeSpan) || typeof(T) == typeof(DateTime)
#if NET6_0_OR_GREATER
        || typeof(T) == typeof(DateOnly) || typeof(T) == typeof(TimeOnly)
#endif
        || typeof(T) == typeof(DateTimeOffset);

    // Only skip validation when neither comparison can call application code.
    internal static bool HasKnownEquality(IEqualityComparer<T> equality)
        => BuiltInElement && ReferenceEquals(equality, EqualityComparer<T>.Default);

    internal static bool HasKnownSemantics(IComparer<T> ordering, IEqualityComparer<T> equality)
        => HasKnownEquality(equality) && ReferenceEquals(ordering, Default);

    // Invalid null keys must still reach the original operation (including its parameter name).
    internal static bool CanSkipKeyCheck(bool known, T key) => known && key is not null;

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
