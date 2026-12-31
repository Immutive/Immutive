using Immutive.StateMachines.Verification;

namespace Trial;

// Optional test environment. One in-order response (or loss) per issued command.
// No external effects, delivery fairness, out-of-order completion or retries are implied.
internal static class Responses
{
    private sealed record Pending<C>(C Command, Pending<C>? Next = null)
    {
        internal static Pending<C> Add(Pending<C>? head, C command, int space)
        {
            if (space == 0) throw new InvalidOperationException("Response bound exceeded; no verdict.");
            return head == null ? new(command) : head with { Next = Add(head.Next, command, space - 1) };
        }
    }

    internal abstract record Move<E>;
    internal sealed record Input<E>(E Value) : Move<E>;
    internal sealed record Reply<E> : Move<E>;
    internal sealed record Lose<E> : Move<E>;

    // Scope the experiment to one question. No protocol type leaks into the machine.
    internal static CheckResult<Move<E>> CompletionPath<S,E,C>(this Machine<S,E,C> machine,
        IEnumerable<E> external, Func<C,E> reply, Func<S,bool> goal, bool allowLoss, int capacity)
        where S:notnull where E:notnull where C:notnull
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        List<Move<E>> moves = [..external.Select(e => new Input<E>(e)), new Reply<E>()];
        if (allowLoss) moves.Add(new Lose<E>());

        var world = new Machine<(S State, Pending<C>? Queue),Move<E>,C>((machine.Initial, null),
            (current, move) =>
            {
                var (state, q) = current;
                E input;
                if (move is Input<E> user) input = user.Value;
                else if (q == null) return new(current);
                else if (move is Lose<E>) return new((state, q.Next));
                else
                {
                    input = reply(q.Command);
                    q = q.Next;
                }
                var step = machine.Step(state, input);
                foreach (var command in step.Commands) q = Pending<C>.Add(q, command, capacity);
                // A received response is consumed even if the machine rejects it.
                return new((step.State, q), step.Commands);
            });
        var space = world.Explore(moves);
        var path = space.CanReachFromEveryState(s => goal(s.State));
        if (path.Verdict == Verdict.Violated)
        {
            var replay = path.Trace.Aggregate(world.Initial, (s, move) => world.Step(s, move).State);
            var fromWitness = new Machine<(S State, Pending<C>? Queue),Move<E>,C>(replay,
                (s, move) => new(world.Step(s, move).State));
            if (fromWitness.Explore(moves).CanReach(s => goal(s.State)).Verdict != Verdict.Violated)
                throw new Exception("Counterexample did not reproduce");
        }
        return path;
    }
}
