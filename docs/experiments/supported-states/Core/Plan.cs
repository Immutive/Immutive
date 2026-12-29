namespace Supported;

// A slot belongs to one logical work item. The journal is saved as a unit.
// State remains Before until the durable acknowledgement has been processed.
public enum Guarantee { None, Keyed, Overwrite }
public enum Stage { Idle, Ready, Armed, Done, Review }
public enum Phase { Idle, Ready, Sending, Ack, Uncertain, Done, Review }
public enum Move { Accept, Arm, Apply, Commit, Retry, Stop, Finished }

public readonly record struct Journal<S, I, E>(
    long Key, I Input, S Before, S Next, E Effect, Guarantee Guarantee, Stage Stage)
    where S : struct where I : struct where E : struct
{
    public S Current => Stage == Stage.Done ? Next : Before;
}

public interface IPort<S, I, E> where S : struct where I : struct where E : struct
{
    // Save persists atomically before returning. Ready must be insert-only.
    void Save(in Journal<S, I, E> journal);
    // True requires a durable success. False means the outcome is unknown.
    // On an exception discard the volatile cursor and reload the journal.
    bool Apply(long key, in E effect);
}

public enum Admission { Parallel, Serial, Ordered }

public static class Protocol
{
    // The caller serializes admission. Jobs own disjoint external destinations.
    public static bool CanStart(ReadOnlySpan<Phase> slots, int slot, Admission policy)
    {
        if (slots[slot] != Phase.Idle) return false;
        if (policy == Admission.Parallel) return true;
        if (policy is not (Admission.Serial or Admission.Ordered))
            throw new ArgumentOutOfRangeException(nameof(policy));
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] == Phase.Done) continue;
            if (slots[i] != Phase.Idle || (policy == Admission.Ordered && i < slot)) return false;
        }
        return true;
    }

    public static bool CanReplay(Guarantee guarantee) => guarantee is Guarantee.Keyed or Guarantee.Overwrite;

    public static Move Next(Phase phase, Guarantee guarantee) => phase switch
    {
        Phase.Idle => Move.Accept,
        Phase.Ready => Move.Arm,
        Phase.Sending => Move.Apply,
        Phase.Ack => Move.Commit,
        Phase.Uncertain => CanReplay(guarantee) ? Move.Retry : Move.Stop,
        Phase.Done or Phase.Review => Move.Finished,
        _ => throw new ArgumentOutOfRangeException(nameof(phase))
    };

    public static Phase Restored(Stage stage) => stage switch
    {
        Stage.Idle => Phase.Idle,
        Stage.Ready => Phase.Ready,
        Stage.Armed => Phase.Uncertain,
        Stage.Done => Phase.Done,
        Stage.Review => Phase.Review,
        _ => throw new ArgumentOutOfRangeException(nameof(stage))
    };
}
