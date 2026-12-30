using System.ComponentModel;
using System.Numerics;

namespace Immutive.Optimize.CompilerServices;

/// <summary>Generator infrastructure. Each instance belongs to one projection, observation and thread.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class Observation<T>(Edits<T> edits, bool explain)
{
    private readonly WeakReference<IReadOnlyList<T>> snapshot = new(null!);
    private Answer answer;
    private int misses, pause;

    /// <summary>Applies the size and reuse policy before computing a result. Returns null to use LINQ.</summary>
    public static Observation<T>? Select(IReadOnlyList<T> input, ref Edits<T>? edits,
        ref Observation<T>? site, bool explain)
    {
        if (input.Count >= 128)
        {
            site ??= new(edits ??= new(), explain);
            if (site.pause == 0) return site;
            site.pause--;
        }
        if (explain) Optimization.Bypass();
        return null;
    }

    // For sums the interval encloses every prefix, including the empty prefix.
    // For predicates Witness is the first decisive row, or -1 if none exists.
    private readonly record struct Answer(long Value, long Low = 0, long High = 0, int Witness = -1);

    /// <summary>Evaluates an Int32 projection widened to Int64 by the lambda.</summary>
    public long WideSum(IReadOnlyList<T> list, Func<T, long> project)
    {
        // Int32 count times any Int32 contribution fits in Int64, including every prefix.
        if (Previous(list, out var old, out int i))
        {
            if (ReferenceEquals(old, list)) return answer.Value;
            long removed = list.Count <= old.Count ? project(old[i]) : 0;
            long added = list.Count >= old.Count ? project(list[i]) : 0;
            return Save(list, new(answer.Value - removed + added), true);
        }
        return Save(list, new(Enumerable.Sum(list, project)), false);
    }

    /// <summary>Evaluates Sum or the numerator of Average for a proven integer projection.</summary>
    public long Sum<TNumber>(IReadOnlyList<T> list, Func<T, TNumber> project, bool widen)
        where TNumber : IBinaryInteger<TNumber>
    {
        bool narrow = !widen && typeof(TNumber) == typeof(int);
        if (Previous(list, out var old, out int i))
        {
            if (ReferenceEquals(old, list)) return answer.Value;
            long removed = list.Count <= old.Count ? long.CreateChecked(project(old[i])) : 0;
            long added = list.Count >= old.Count ? long.CreateChecked(project(list[i])) : 0;
            // A new prefix is either an old prefix, or an old prefix plus the delta.
            // Subtract in Int128 even when both operands and the final sum fit in Int64.
            Int128 delta = (Int128)added - removed;
            Int128 low = answer.Low + Int128.Min(delta, 0);
            Int128 high = answer.High + Int128.Max(delta, 0);
            if (low >= (narrow ? int.MinValue : long.MinValue) &&
                high <= (narrow ? int.MaxValue : long.MaxValue))
                return Save(list, new((long)(answer.Value + delta), (long)low, (long)high), true);
        }

        long sum = 0, min = 0, max = 0;
        foreach (T row in list)
        {
            sum = checked(sum + long.CreateChecked(project(row)));
            if (narrow) _ = checked((int)sum);
            min = Math.Min(min, sum);
            max = Math.Max(max, sum);
        }
        return Save(list, new(sum, min, max), false);
    }

    /// <summary>Evaluates Min or Max on a nonempty list.</summary>
    public long Extreme<TNumber>(IReadOnlyList<T> list, Func<T, TNumber> project, bool maximum)
        where TNumber : IBinaryInteger<TNumber>
    {
        long Pick(long x, long y) => maximum ? Math.Max(x, y) : Math.Min(x, y);
        long empty = maximum ? long.MinValue : long.MaxValue;
        if (Previous(list, out var old, out int i))
        {
            if (ReferenceEquals(old, list)) return answer.Value;
            long added = list.Count >= old.Count ? long.CreateChecked(project(list[i])) : empty;
            if (list.Count > old.Count || Pick(answer.Value, added) == added ||
                long.CreateChecked(project(old[i])) != answer.Value)
                return Save(list, new(Pick(answer.Value, added)), true);
        }
        long best = empty;
        foreach (T row in list) best = Pick(best, long.CreateChecked(project(row)));
        return Save(list, new(best), false);
    }

    /// <summary>Evaluates Count with a proven total predicate.</summary>
    public int Count(IReadOnlyList<T> list, Func<T, bool> test)
    {
        if (Previous(list, out var old, out int i))
        {
            if (ReferenceEquals(old, list)) return (int)answer.Value;
            int removed = list.Count <= old.Count && test(old[i]) ? 1 : 0;
            int added = list.Count >= old.Count && test(list[i]) ? 1 : 0;
            return (int)Save(list, new(answer.Value - removed + added), true);
        }
        return (int)Save(list, new(Enumerable.Count(list, test)), false);
    }

    /// <summary>Evaluates Any or All without inspecting rows past a known decisive row.</summary>
    public bool Exists(IReadOnlyList<T> list, Func<T, bool> test, bool all)
    {
        if (Previous(list, out var old, out int i))
        {
            int witness = answer.Witness;
            if (ReferenceEquals(old, list)) return (witness >= 0) != all;
            if (witness < 0 || i <= witness)
            {
                if (list.Count >= old.Count && test(list[i]) != all) witness = i;
                else if (witness >= 0)
                {
                    if (i == witness && list.Count <= old.Count) return Search(list, test, all);
                    witness += list.Count - old.Count;
                }
            }
            return StoreWitness(list, witness, all, true);
        }
        return Search(list, test, all);
    }

    private bool Search(IReadOnlyList<T> list, Func<T, bool> test, bool all)
    {
        int i = 0;
        foreach (T row in list)
        {
            if (test(row) != all) return StoreWitness(list, i, all, false);
            i++;
        }
        return StoreWitness(list, -1, all, false);
    }

    private bool StoreWitness(IReadOnlyList<T> list, int witness, bool all, bool update)
    {
        Save(list, new(0, Witness: witness), update);
        return (witness >= 0) != all;
    }

    private bool Previous(IReadOnlyList<T> list, out IReadOnlyList<T> old, out int index)
    {
        index = -1;
        if (!snapshot.TryGetTarget(out old!)) return false;
        if (!ReferenceEquals(old, list)) return edits.Connects(old, list, out index);
        misses = 0;
        if (explain) Optimization.Hit();
        return true;
    }

    private long Save(IReadOnlyList<T> list, Answer next, bool update)
    {
        // No evidence is published until the entire evaluation has succeeded.
        if (update) misses = 0;
        else if (++misses == 4)
        {
            misses = 0;
            pause = 8;
        }
        answer = next;
        snapshot.SetTarget(list);
        if (explain)
        {
            if (update) Optimization.Update();
            else Optimization.Scan();
        }
        return next.Value;
    }
}
