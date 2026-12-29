using System.Runtime.CompilerServices;

namespace Supported;

// A fresh, exclusively reserved slot can go straight from acceptance to
// dispatch. Only the scheduler may establish freshness. Restart uses Resume.
public static class Work<S, I, E> where S : struct where I : struct where E : struct
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (Phase Status, string? Error) RunNew<TPort>(ref TPort port, long key, S initial, I input,
        Func<S, I, (S Next, E Effect, string? Error)> decide, Guarantee guarantee)
        where TPort : IPort<S, I, E>
    {
        if (Validate(key, guarantee) is string reason) return (Phase.Idle, reason);
        var (next, effect, error) = decide(initial, input);
        if (error != null) return (Phase.Idle, error);
        var journal = new Journal<S, I, E>(key, input, initial, next, effect, guarantee, Stage.Ready);
        port.Save(journal);
        journal = journal with { Stage = Stage.Armed };
        port.Save(journal);
        if (!port.Apply(journal.Key, journal.Effect)) return (Phase.Uncertain, null);
        port.Save(journal with { Stage = Stage.Done });
        return (Phase.Done, null);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Phase Resume<TPort>(ref TPort port, in Journal<S, I, E> journal)
        where TPort : IPort<S, I, E>
    {
        if (journal.Stage != Stage.Armed || !Protocol.CanReplay(journal.Guarantee))
            return ResumeOther(ref port, journal);
        if (!port.Apply(journal.Key, journal.Effect)) return Phase.Uncertain;
        port.Save(journal with { Stage = Stage.Done });
        return Phase.Done;
    }

    private static Phase ResumeOther<TPort>(ref TPort port, Journal<S, I, E> journal)
        where TPort : IPort<S, I, E> => new Lane<S, I, E>(journal).Run(ref port);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string? Validate(long key, Guarantee guarantee)
    {
        if (key <= 0) return "invalid key";
        if (guarantee is not (Guarantee.Keyed or Guarantee.Overwrite or Guarantee.None))
            return "unsupported guarantee";
        return null;
    }
}
