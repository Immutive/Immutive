namespace Immutive.ValueCollections;

internal static class ImmutableListOperations
{
    internal static int IndexOf<T>(IValueList<T> source, T item, int index, int count,
        IEqualityComparer<T>? equalityComparer)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, source.Count);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > source.Count - index) throw new ArgumentOutOfRangeException(nameof(count));
        if (count == 0) return -1;

        var comparer = equalityComparer ?? EqualityComparer<T>.Default;
        int position = 0;
        int end = index + count;
        foreach (var candidate in source)
        {
            if (position == end) break;
            if (position >= index && comparer.Equals(candidate, item)) return position;
            position++;
        }
        return -1;
    }

    internal static int LastIndexOf<T>(IValueList<T> source, T item, int index, int count,
        IEqualityComparer<T>? equalityComparer)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        if (index >= source.Count && (source.Count != 0 || index != 0))
            throw new ArgumentOutOfRangeException(nameof(index));
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count > source.Count || count > index + 1) throw new ArgumentOutOfRangeException(nameof(count));
        if (count == 0) return -1;

        var comparer = equalityComparer ?? EqualityComparer<T>.Default;
        int position = 0;
        int start = index - count + 1;
        int lastMatch = -1;
        foreach (var candidate in source)
        {
            if (position > index) break;
            if (position >= start && comparer.Equals(candidate, item)) lastMatch = position;
            position++;
        }
        return lastMatch;
    }

    internal static IValueList<T> Remove<T>(IValueList<T> source, T value, IEqualityComparer<T>? equalityComparer)
    {
        int index = IndexOf(source, value, 0, source.Count, equalityComparer);
        return index < 0 ? source : source.RemoveAt(index);
    }

    internal static IValueList<T> Replace<T>(IValueList<T> source, T oldValue, T newValue,
        IEqualityComparer<T>? equalityComparer)
    {
        int index = IndexOf(source, oldValue, 0, source.Count, equalityComparer);
        if (index < 0) throw new ArgumentException("The value to replace was not found in the list.", nameof(oldValue));
        return source.SetItem(index, newValue);
    }

    internal static IValueList<T> RemoveAll<T>(IValueList<T> source, Predicate<T> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        var remaining = new List<T>(source.Count);
        bool changed = false;
        foreach (var item in source)
        {
            if (match(item)) changed = true;
            else remaining.Add(item);
        }
        return changed ? ValueCollectionExtensions.AddRange(source.Clear(), remaining) : source;
    }

    internal static IValueList<T> RemoveRange<T>(IValueList<T> source, IEnumerable<T> items,
        IEqualityComparer<T>? equalityComparer)
    {
        ArgumentNullException.ThrowIfNull(items);
        var comparer = equalityComparer ?? EqualityComparer<T>.Default;
        var remaining = new List<T>(source);
        bool changed = false;
        foreach (var item in items)
        {
            int index = remaining.FindIndex(candidate => comparer.Equals(candidate, item));
            if (index < 0) continue;
            remaining.RemoveAt(index);
            changed = true;
        }
        return changed ? ValueCollectionExtensions.AddRange(source.Clear(), remaining) : source;
    }
}
