namespace Supported;

// One serialized owner per slot. Never revive an in-memory copy after a fault.
// Only Checkpoint crosses the restart boundary. Phase is volatile.
public record struct Lane<S, I, E> where S : struct where I : struct where E : struct
{
    public Journal<S, I, E> Checkpoint { get; private set; }
    public Phase Phase { get; private set; }

    public Lane(Journal<S, I, E> checkpoint)
    {
        Checkpoint = checkpoint;
        Phase = Protocol.Restored(checkpoint.Stage);
    }

    public string? Accept<TPort>(ref TPort port, long key, S state, I input,
        Func<S, I, (S Next, E Effect, string? Error)> decide, Guarantee guarantee)
        where TPort : IPort<S, I, E>
    {
        if (Work<S, I, E>.Validate(key, guarantee) is string reason) return reason;
        if (Phase != Phase.Idle)
        {
            if (Checkpoint.Key != key) return "occupied";
            if (!EqualityComparer<I>.Default.Equals(input, Checkpoint.Input) ||
                guarantee != Checkpoint.Guarantee) return "key conflict";
            return null; // Existing request. The caller can inspect its phase.
        }
        var (next, effect, error) = decide(state, input);
        if (error != null) return error;
        var journal = new Journal<S, I, E>(key, input, state, next, effect, guarantee, Stage.Ready);
        port.Save(journal);
        Checkpoint = journal;
        Phase = Phase.Ready;
        return null;
    }

    // The same steps run against memory, files and the graph checker.
    public Move Step<TPort>(ref TPort port) where TPort : IPort<S, I, E>
    {
        Move move = Protocol.Next(Phase, Checkpoint.Guarantee);
        switch (move)
        {
            case Move.Arm:
                Save(ref port, Stage.Armed);
                Phase = Phase.Sending;
                break;
            case Move.Retry:
                Phase = Phase.Sending;
                break;
            case Move.Apply:
                Phase = Phase.Uncertain;
                if (port.Apply(Checkpoint.Key, Checkpoint.Effect)) Phase = Phase.Ack;
                break;
            case Move.Commit:
                Save(ref port, Stage.Done);
                Phase = Phase.Done;
                break;
            case Move.Stop:
                Save(ref port, Stage.Review);
                Phase = Phase.Review;
                break;
            case Move.Accept:
                throw new InvalidOperationException("Accept a request first");
        }
        return move;
    }

    public Phase Run<TPort>(ref TPort port) where TPort : IPort<S, I, E>
    {
        while (Phase is not (Phase.Done or Phase.Review))
            if (Step(ref port) == Move.Apply && Phase == Phase.Uncertain) break;
        return Phase;
    }

    private void Save<TPort>(ref TPort port, Stage stage) where TPort : IPort<S, I, E>
    {
        var journal = Checkpoint with { Stage = stage };
        port.Save(journal);
        Checkpoint = journal;
    }
}
