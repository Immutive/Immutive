[AttributeUsage(AttributeTargets.Class)]
internal sealed class CommandsAttribute : Attribute;

internal readonly record struct Edit(Func<State, State> Change, Func<State, int>? Observe = null);
internal readonly record struct Reply(bool Accepted, int Value = 0);
internal readonly record struct Attempt(State After, Reply Reply);
internal enum Verdict { Independent, Invariant, Replayed, ReplyConflict, StateConflict }
internal readonly record struct Result(Verdict Verdict, State After, Reply? First = null, Reply? Second = null);

internal readonly record struct Definition(Edit Edit, ulong Reads, ulong Writes)
{
    public Attempt Run(State before, Func<State, bool> allows)
    {
        var candidate = Edit.Change(before);
        return allows(candidate)
            ? new(candidate, new(true, Edit.Observe?.Invoke(candidate) ?? 0))
            : new(before, new(false));
    }

    public bool IndependentOf(Definition other) =>
        (Writes & (other.Reads | other.Writes)) == 0 && (Reads & other.Writes) == 0;
}

internal static class Engine
{
    // Safety means both orders preserve each original reply AND produce the
    // same state. A rejection is an observable reply with no state change.
    internal static Result Merge(State before, Definition a, Definition b, ulong guardReads,
        Func<State, bool> allows, Func<State, State, ulong, State> overlay, bool parallel)
    {
        var (x, y) = parallel ? Fork(before, a, b, allows)
                              : (a.Run(before, allows), b.Run(before, allows));
        if (a.IndependentOf(b))
        {
            bool affectsA = (a.Writes & guardReads) != 0;
            bool affectsB = (b.Writes & guardReads) != 0;
            if (!affectsA && !affectsB)
                return new(Verdict.Independent, overlay(x.After, y.After, b.Writes), x.Reply, y.Reply);

            // The guard's truth is itself an invariant on valid inputs. If only
            // one update can affect it, the other always observes true, even
            // when the first changes every field the guard actually reads.
            if (affectsA != affectsB && allows(before))
                return new(Verdict.Invariant, overlay(x.After, y.After, b.Writes), x.Reply, y.Reply);
        }

        var ab = b.Run(x.After, allows);
        var ba = a.Run(y.After, allows);
        if (x.Reply != ba.Reply || y.Reply != ab.Reply)
            return new(Verdict.ReplyConflict, before);
        if (ab.After != ba.After)
            return new(Verdict.StateConflict, before);
        return new(Verdict.Replayed, ab.After, x.Reply, y.Reply);
    }

    private static (Attempt, Attempt) Fork(State before, Definition a, Definition b, Func<State, bool> allows)
    {
        Attempt x = default, y = default;
        Parallel.Invoke(() => x = a.Run(before, allows), () => y = b.Run(before, allows));
        return (x, y);
    }
}
