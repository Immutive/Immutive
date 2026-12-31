using System.Collections.Immutable;

namespace Optics;

// Partial focus. A missing or ambiguous key cannot be used to produce a new root.
internal sealed class Focus<T, V>(Func<T, V> read, Func<T, V, T> replace)
{
    public V Get(T root) => read(root);
    public T Set(T root, V value) => replace(root, value);

    public Focus<U, V> Inside<U>(Func<U, T> child, Func<U, T, U> rebuild) =>
        new(x => Get(child(x)), (x, value) => rebuild(x, Set(child(x), value)));

    public Focus<U, V> ByKey<U>(int id, Func<U, ImmutableArray<T>> rows,
        Func<T, int> key, Func<U, ImmutableArray<T>, U> rebuild)
    {
        V Read(U x)
        {
            var items = rows(x);
            return Get(items[Unique.Find(items, id, key)]);
        }
        U Write(U x, V value)
        {
            var items = rows(x);
            int i = Unique.Find(items, id, key);
            return rebuild(x, items.SetItem(i, Set(items[i], value)));
        }
        return new(Read, Write);
    }

    public Focus<T, V> Under(int expected, Func<T, int> key)
    {
        T Require(T x) => key(x) == expected ? x : throw new WrongOwner();
        return new(x => Get(Require(x)), (x, value) => Set(Require(x), value));
    }
}

internal sealed class WrongOwner : Exception;
internal sealed class AmbiguousRow : Exception;

internal static class Unique
{
    public static int Find<T>(ImmutableArray<T> rows, int id, Func<T, int> key)
    {
        int found = -1;
        for (int i = 0; i < rows.Length; i++)
            if (key(rows[i]) == id)
                found = found < 0 ? i : throw new AmbiguousRow();
        return found >= 0 ? found : throw new KeyNotFoundException();
    }
}
