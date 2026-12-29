using System.Runtime.CompilerServices;

namespace Supported;

// Test adapter. The journal and the external record survive independently.
// No run can observe Writes from the controller. The checker distinguishes 0, 1, 2+.
public record struct MemoryPort<S, I, E>(bool Keyed, bool DropNextReply = false) : IPort<S, I, E>
    where S : struct where I : struct where E : struct
{
    public Journal<S, I, E> Saved { get; private set; }
    public int Writes { get; private set; }
    public E Last { get; private set; }
    public long ExternalKey { get; private set; }

    // The benchmark must retain intermediate writes even if a later stage
    // overwrites the journal before anyone reads it on the happy path.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Save(in Journal<S, I, E> journal)
    {
        if (journal.Stage == Stage.Ready && Saved.Stage != Stage.Idle)
            throw new InvalidOperationException("Slot already in use");
        Saved = journal;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool Apply(long key, in E effect)
    {
        bool ack = !DropNextReply;
        DropNextReply = false;
        if (Keyed && Writes > 0)
        {
            if (ExternalKey != key || !EqualityComparer<E>.Default.Equals(Last, effect))
                throw new InvalidOperationException("Conflicting external key or payload");
            return ack;
        }
        ExternalKey = key;
        Last = effect;
        Writes = Math.Min(2, Writes + 1);
        return ack;
    }
}
