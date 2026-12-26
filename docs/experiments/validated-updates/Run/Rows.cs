using System.Collections.Immutable;

namespace P4a;

// Immutable commands, no live handles. Keys are resolved at the point of use.
internal enum Kind { Set, Add, Remove, Move }
internal readonly record struct Edit<T>(Kind Kind, int Key, int Value, T? Item = null) where T : class
{
    internal static Edit<T> Set(int key, int value) => new(Kind.Set, key, value);
    internal static Edit<T> Add(T row) => new(Kind.Add, 0, 0, row);
    internal static Edit<T> Remove(int key) => new(Kind.Remove, key, 0);
    internal static Edit<T> Move(int key, int index) => new(Kind.Move, key, index);
}

internal interface IRow<T>
{
    static abstract int Key(T row);
    static abstract T Set(T row, int value);
}

// The two generators cannot infer the meaning of a key or the order of a move.
// Share this source, without importing Editing or a schema into either option.
internal static class Rows<T, TRow> where T : class where TRow : IRow<T>
{
    internal static ImmutableArray<T> Apply(ImmutableArray<T> source, ReadOnlySpan<Edit<T>> edits)
    {
        if (edits.IsEmpty) return source;
        var buffer = source.ToBuilder();
        bool useIndex = source.Length > 32 && edits.Length > 1;
        HashSet<int>? removed = null;
        Dictionary<int, int>? positions = null;
        foreach (var edit in edits)
        {
            if (edit.Kind == Kind.Add)
            {
                var row = edit.Item ?? throw new ArgumentException("Missing row");
                if (removed?.Contains(TRow.Key(row)) == true || Find(TRow.Key(row)) >= 0) throw new ArgumentException("Duplicate key");
                buffer.Add(row);
                positions = null;
                continue;
            }
            int index = Find(edit.Key);
            if (index < 0) throw new ArgumentException("Missing key");
            switch (edit.Kind)
            {
                case Kind.Set:
                    var replacement = TRow.Set(buffer[index], edit.Value);
                    if (TRow.Key(replacement) != edit.Key) throw new ArgumentException("Key changed");
                    buffer[index] = replacement;
                    break;
                case Kind.Remove:
                    (removed ??= []).Add(edit.Key);
                    buffer.RemoveAt(index);
                    positions = null;
                    break;
                case Kind.Move:
                    if ((uint)edit.Value >= buffer.Count) throw new ArgumentOutOfRangeException(nameof(edits));
                    var moving = buffer[index];
                    buffer.RemoveAt(index);
                    buffer.Insert(edit.Value, moving);
                    positions = null;
                    break;
                default: throw new ArgumentException("Unknown operation");
            }
        }
        return buffer.DrainToImmutable();

        int Find(int key)
        {
            if (!useIndex)
            {
                for (int i = 0; i < buffer.Count; i++)
                    if (TRow.Key(buffer[i]) == key) return i;
                return -1;
            }
            if (positions == null)
            {
                positions = new(buffer.Count);
                for (int i = 0; i < buffer.Count; i++) positions.Add(TRow.Key(buffer[i]), i);
            }
            return positions.GetValueOrDefault(key, -1);
        }
    }
}
