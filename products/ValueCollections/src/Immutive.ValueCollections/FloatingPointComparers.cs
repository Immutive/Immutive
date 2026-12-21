namespace Immutive.ValueCollections;

/// <summary>Provides shared floating-point equality comparers with consistent hashes for NaN values.</summary>
/// <remarks>
/// All NaN values compare equal regardless of their sign or payload and receive the same hash code,
/// including on .NET Framework. Positive and negative zero compare equal. Other values retain the
/// runtime's numeric equality and hash behavior. Nullable comparers treat null only as equal to null
/// and give it hash code zero. These comparers do not change the standard default comparers or the
/// behavior of comparers for other types. Hash codes are not intended for persistent storage.
/// </remarks>
public static class FloatingPointComparers
{
    /// <summary>Gets the shared comparer for <see cref="double"/> values.</summary>
    public static IEqualityComparer<double> Double { get; } = new DoubleComparer();

    /// <summary>Gets the shared comparer for <see cref="float"/> values.</summary>
    public static IEqualityComparer<float> Single { get; } = new SingleComparer();

    /// <summary>Gets the shared comparer for nullable <see cref="double"/> values.</summary>
    public static IEqualityComparer<double?> NullableDouble { get; } = new NullableComparer<double>(Double);

    /// <summary>Gets the shared comparer for nullable <see cref="float"/> values.</summary>
    public static IEqualityComparer<float?> NullableSingle { get; } = new NullableComparer<float>(Single);

    private sealed class DoubleComparer : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => x.Equals(y);

        public int GetHashCode(double value) => double.IsNaN(value) ? double.NaN.GetHashCode() : value.GetHashCode();
    }

    private sealed class SingleComparer : IEqualityComparer<float>
    {
        public bool Equals(float x, float y) => x.Equals(y);

        public int GetHashCode(float value) => float.IsNaN(value) ? float.NaN.GetHashCode() : value.GetHashCode();
    }

    private sealed class NullableComparer<T>(IEqualityComparer<T> comparer) : IEqualityComparer<T?> where T : struct
    {
        public bool Equals(T? x, T? y)
            => x.HasValue == y.HasValue && (!x.HasValue || comparer.Equals(x.GetValueOrDefault(), y.GetValueOrDefault()));

        public int GetHashCode(T? value) => value.HasValue ? comparer.GetHashCode(value.GetValueOrDefault()) : 0;
    }
}
