using System.Collections.Immutable;
using Immutive.StateMachines;

internal static class Handling
{
    private const int Count = 1_000_000;
    // Same cycle as local-mixed. Four acceptances, two cancellations and two invalid targets.
    private static readonly Command[] Inputs =
    [
        Command.Add, Command.Add, Command.Cancel, Command.Remove,
        Command.Remove, Command.Remove, Command.Cancel, Command.Add
    ];

    public static void Run()
    {
        foreach (bool emit in new[] { false, true })
        {
            var transition = new Transition<int, Command, Delta>(1, (state, input) =>
            {
                if (input == Command.Cancel) return Decision.Reject("cancelled");
                int next = Rule.Next(state, input);
                return emit ? Decision.Accept(next, new Delta(next - state)) : Decision.Accept(next);
            }, Rule.Valid);

            var hand = new Hand(emit);
            var api = transition.Start();
            for (int i = 0; i < 2 * Inputs.Length; i++)
            {
                var expected = hand.Handle(Inputs[i % Inputs.Length]);
                var actual = api.Handle(Inputs[i % Inputs.Length]);
                if (actual.Accepted != expected.Accepted || actual.Error != expected.Error ||
                    actual.Version != expected.Version || actual.State != expected.State ||
                    !actual.Commands.SequenceEqual(expected.Commands) ||
                    api.Current != new Snapshot<int>(expected.Version, expected.State))
                    throw new InvalidOperationException("Handle mismatch");
            }

            // Versions in cycle zero: 1,1,1,2,3,3,3,4. Each new cycle adds 4 to all eight.
            // The states sum to 8. Two positive and two negative deltas score 8 in total.
            long cycles = Count / Inputs.Length;
            long first = 18 + 8 + 4 + 2 * "cancelled".Length + 2 * "Invalid target state.".Length + (emit ? 8 : 0);
            long checksum = cycles * first + 16 * cycles * (cycles - 1);
            Benchmark.Compare(emit ? "handle-one" : "handle-zero", Count, checksum,
                () => RunHand(emit), () => RunApi(transition));
        }
    }

    private static long RunHand(bool emit)
    {
        var owner = new Hand(emit);
        long score = 0;
        for (int i = 0; i < Count; i++)
        {
            var result = owner.Handle(Inputs[i % Inputs.Length]);
            score += result.Version + result.State + (result.Error?.Length ?? 1);
            foreach (var delta in result.Commands) score += 2 + delta.Amount;
        }
        return score;
    }

    private static long RunApi(Transition<int, Command, Delta> transition)
    {
        var owner = transition.Start();
        long score = 0;
        for (int i = 0; i < Count; i++)
        {
            var result = owner.Handle(Inputs[i % Inputs.Length]);
            score += result.Version + result.State + (result.Error?.Length ?? 1);
            foreach (var delta in result.Commands) score += 2 + delta.Amount;
        }
        return score;
    }

    private readonly record struct Outcome(long Version, int State, bool Accepted, string? Error,
        ImmutableArray<Delta> Commands);

    private sealed class Hand(bool emit)
    {
        private readonly Lock gate = new();
        private int state = 1;
        private long version;

        public Outcome Handle(Command input)
        {
            if (gate.IsHeldByCurrentThread) throw new InvalidOperationException("Recursive Handle");
            using var scope = gate.EnterScope();
            if (!Rule.Valid(state)) return new(version, state, false, "Invalid source state.", []);
            if (input == Command.Cancel) return new(version, state, false, "cancelled", []);
            int next = Rule.Next(state, input);
            // Both sides build the proposal before target validation, even when it will be rejected.
            ImmutableArray<Delta> commands = emit ? [new Delta(next - state)] : [];
            if (!Rule.Valid(next)) return new(version, state, false, "Invalid target state.", []);
            version = checked(version + 1);
            state = next;
            return new(version, state, true, null, commands);
        }
    }
}
