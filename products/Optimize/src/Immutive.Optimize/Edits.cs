using System.ComponentModel;

namespace Immutive.Optimize.CompilerServices;

/// <summary>Generator infrastructure. One thread-confined edit per element type and consuming assembly.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class Edits<T>
{
    private readonly WeakReference<IReadOnlyList<T>> before = new(null!);
    private readonly WeakReference<IReadOnlyList<T>> after = new(null!);
    private int position;

    /// <summary>Records a successful single edit. The index is in the original list for deletion.</summary>
    public void Record(IReadOnlyList<T> original, IReadOnlyList<T> result, int index)
    {
        before.SetTarget(original);
        after.SetTarget(result);
        position = index;
    }

    internal bool Connects(IReadOnlyList<T> original, IReadOnlyList<T> result, out int index)
    {
        index = position;
        return after.TryGetTarget(out var to) && ReferenceEquals(to, result)
            && before.TryGetTarget(out var from) && ReferenceEquals(from, original);
    }
}
