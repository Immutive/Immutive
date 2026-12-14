using System.Diagnostics.CodeAnalysis;

namespace Immutive.StructuralView.Engine;

// The storage comparer owns equality of non-value cases, including their tags.
// Basic values and non-value cases cannot compare equal to one another.
internal sealed class CatalogVariantComparer<TStorage, TBasic>(
    Func<TStorage, (bool IsValue, TBasic Value)> extract,
    IEqualityComparer<TBasic> basic,
    IEqualityComparer<TStorage> other) : IEqualityComparer<TStorage>
{
    public bool Equals(TStorage? x, TStorage? y)
    {
        if (x is null || y is null) return x is null && y is null;
        var left = extract(x);
        var right = extract(y);
        if (left.IsValue != right.IsValue) return false;
        if (!left.IsValue) return other.Equals(x, y);
        if (left.Value is null || right.Value is null)
            return left.Value is null && right.Value is null;
        return basic.Equals(left.Value, right.Value);
    }

    public int GetHashCode([DisallowNull] TStorage obj)
    {
        var payload = extract(obj);
        if (!payload.IsValue) return HashCode.Combine(false, other.GetHashCode(obj));
        return HashCode.Combine(true, payload.Value is null ? 0 : basic.GetHashCode(payload.Value));
    }
}
