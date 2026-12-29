namespace Supported;

// Compare every externally observable call, including calls between which
// the process can disappear. A final-state-only assertion could miss a reorder.
internal static class Equivalence
{
    private sealed class Trace<S, I, E>(MemoryPort<S, I, E> state) : IPort<S, I, E>
        where S : struct where I : struct where E : struct
    {
        public MemoryPort<S, I, E> Port = state;
        public readonly List<(string Call, MemoryPort<S, I, E> State)> Calls = [];

        public void Save(in Journal<S, I, E> journal)
        {
            Port.Save(journal);
            Calls.Add(("save", Port));
        }

        public bool Apply(long key, in E effect)
        {
            bool ack = Port.Apply(key, effect);
            Calls.Add((ack ? "ack" : "unknown", Port));
            return ack;
        }
    }

    public static void Check<S, I, E>(Example<S, I, E> x, Guarantee guarantee, MemoryPort<S, I, E> initial)
        where S : struct where I : struct where E : struct
    {
        foreach (bool lose in new[] { false, true })
        {
            var start = initial with { DropNextReply = lose };
            var slow = new Trace<S, I, E>(start);
            var fast = new Trace<S, I, E>(start);
            var lane = new Lane<S, I, E>(start.Saved);
            Phase result;
            if (lane.Phase == Phase.Idle)
            {
                var error = lane.Accept(ref slow, 1, x.Initial, x.Input, x.Decide, guarantee);
                var actual = Work<S, I, E>.RunNew(ref fast, 1, x.Initial, x.Input, x.Decide, guarantee);
                if (error != null || actual.Error != null) throw new InvalidOperationException("Valid request");
                result = actual.Status;
            }
            else result = Work<S, I, E>.Resume(ref fast, start.Saved);

            if (lane.Run(ref slow) != result || slow.Port != fast.Port || !slow.Calls.SequenceEqual(fast.Calls))
                throw new InvalidOperationException($"Different trace for {x.Name} at {start.Saved.Stage}");
        }
    }
}
