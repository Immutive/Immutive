using Immutive.StateMachines;
using static Trial.ReportCommand;
using static Trial.DeviceCommand;

namespace Trial;

internal static class TransitionCover
{
    // FIFO yields a shortest prefix to each model state. Keep every outgoing test,
    // including refusals and loops. Null means inconclusive: never use a partial suite.
    internal static List<I[]>? Generate<S, I>(
        S initial, IReadOnlyList<I> inputs, Func<S, I, S> next, int maxCases)
        where S : notnull where I : struct, Enum
    {
        var alphabet = Enum.GetValues<I>().ToHashSet();
        if (alphabet.Count == 0 || alphabet.Count != inputs.Count || !alphabet.SetEquals(inputs))
            return null;

        var cases = new List<I[]>();
        var seen = new HashSet<S> { initial };
        var queue = new Queue<(S State, I[] Prefix)>();
        queue.Enqueue((initial, []));
        while (queue.TryDequeue(out var node))
        {
            foreach (var input in inputs)
            {
                if (cases.Count >= maxCases) return null;
                I[] path = [.. node.Prefix, input];
                cases.Add(path);
                var target = next(node.State, input);
                if (seen.Add(target)) queue.Enqueue((target, path));
            }
        }
        return cases;
    }
}

internal static class Program
{
    private enum Fault { None, Missing, Extra, StalePayload, State, OverReject, OverAccept, History }

    public static void Main()
    {
        Compare(Samples.Reports, Examples.Reports(), 6, [Approve, Publish], EditB,
            new PublishReport(Copy.A), [EditB, Approve, Publish]);
        Compare(Samples.Device, Examples.Device(), 9, [Prepare, Ready1, Start], Cancel,
            new StartMotor(1), [Prepare, Cancel, Prepare, Ready2, Start]);
        Console.WriteLine("Bounded tests of plans only. No external sends, delivery guarantee or proof for arbitrary histories.");
    }

    private static void Compare<S, I, E>(Spec<S, I, E> spec, Expectations<S, I, E> rules,
        int states, I[] success, I alternate, E firstMessage, I[] regression)
        where S : notnull where I : struct, Enum where E : struct
    {
        var original = spec.Compile();
        if (!Equals(original.Initial, rules.Initial)) throw new InvalidOperationException("Initial state mismatch");
        var send = success[^1];
        var inputs = spec.Inputs;
        // Use the frozen original for generation. Expected results come only from the separate table.
        S Next(S s, I i) => original.Step(s, i).State;
        (S, bool) Monitor((S State, bool Refused) node, I input)
        {
            var step = original.Step(node.State, input);
            return (step.State, node.Refused || (input.Equals(send) && !step.Accepted));
        }

        const int budget = 100;
        var cover = TransitionCover.Generate(rules.Initial, inputs, Next, budget)
            ?? throw new InvalidOperationException("Inconclusive transition cover");
        var referenceCover = TransitionCover.Generate(rules.Initial, inputs,
            (s, i) => rules.Read(s, i).State, budget);
        if (referenceCover is null || cover.Count != referenceCover.Count ||
            !cover.Zip(referenceCover).All(pair => pair.First.SequenceEqual(pair.Second)))
            throw new InvalidOperationException("Generation missed a shortest prefix from the independent model.");
        var monitored = TransitionCover.Generate((rules.Initial, false), inputs, Monitor, budget)
            ?? throw new InvalidOperationException("Inconclusive monitored cover");
        if (cover.Count != states * inputs.Count || monitored.Count != 2 * cover.Count ||
            TransitionCover.Generate(rules.Initial, inputs.Skip(1).ToArray(), Next, budget) != null ||
            TransitionCover.Generate(rules.Initial, inputs, Next, cover.Count - 1) != null)
            throw new InvalidOperationException("Unexpected coverage or incomplete suite treated as complete");

        Console.WriteLine($"{typeof(S).Name} | {states} states | cases/steps path=1/{success.Length} " +
            $"cover={cover.Count}/{cover.Sum(p => p.Length)} monitored={monitored.Count}/{monitored.Sum(p => p.Length)}");
        Console.WriteLine("Missing input or insufficient budget gives an inconclusive result. X = detected.");
        Console.WriteLine("              path / cover(accept,state) / cover(+effect) / monitored(+effect)");
        foreach (var (fault, expected) in new[]
        {
            (Fault.None, "...."), (Fault.Missing, "X.XX"), (Fault.Extra, "..XX"),
            (Fault.StalePayload, "..XX"), (Fault.State, ".XXX"), (Fault.OverReject, ".XXX"),
            (Fault.OverAccept, ".XXX"), (Fault.History, "...X")
        })
        {
            var witness = Find(monitored, fault, true);
            var hits = string.Concat(
                Mark(Find([success], fault, true)), Mark(Find(cover, fault, false)),
                Mark(Find(cover, fault, true)), Mark(witness));
            Console.WriteLine($"{fault,-13} {hits}  {string.Join(", ", witness ?? [])}");
            if (hits != expected) throw new InvalidOperationException($"Unexpected detection for {fault}");
            if (fault == Fault.StalePayload)
            {
                if (witness == null || !witness.SequenceEqual(regression) ||
                    Find([witness], fault, true, explain: true) == null || Find([witness], Fault.None, true) != null)
                    throw new InvalidOperationException("Generated regression failed to replay");
                Console.WriteLine("  Replay detected the stale payload. The original passed.");
            }
        }

        static char Mark(I[]? path) => path == null ? '.' : 'X';

        // Mutate a real decision and exercise the package's Step boundary. A faulty
        // caller may remember a previous attempt even when the action was refused.
        StateMachine<S, I, Intent<E>> Candidate(Fault fault, bool attempted) =>
            fault == Fault.None ? original : new(original.Initial, (state, input) =>
            {
                var step = original.Step(state, input);
                if (!step.Accepted)
                    return fault == Fault.OverAccept && input.Equals(send)
                        ? Decision<S, Intent<E>>.Accept(state, Intent<E>.Local)
                        : Decision<S, Intent<E>>.Reject(step.Error!);
                if (fault == Fault.OverReject && input.Equals(alternate))
                    return Decision<S, Intent<E>>.Reject("Injected refusal");
                var target = fault == Fault.State && input.Equals(alternate) ? state : step.State;
                var effect = fault switch
                {
                    Fault.Missing => Intent<E>.Local,
                    Fault.Extra when input.Equals(alternate) => Intent<E>.Send(firstMessage),
                    Fault.StalePayload when step.Effect.Kind == IntentKind.Send => Intent<E>.Send(firstMessage),
                    Fault.History when attempted => Intent<E>.Local,
                    _ => step.Effect
                };
                return Decision<S, Intent<E>>.Accept(target, effect);
            });

        I[]? Find(IEnumerable<I[]> cases, Fault fault, bool checkEffect, bool explain = false)
        {
            var fresh = Candidate(fault, false);
            var repeated = Candidate(fault, true);
            foreach (var path in cases)
            {
                var state = original.Initial;
                bool attempted = false;
                for (int j = 0; j < path.Length; j++)
                {
                    var input = path[j];
                    var want = rules.Read(state, input);
                    var step = (attempted ? repeated : fresh).Step(state, input);
                    bool differs = want.Accepted != step.Accepted || !Equals(want.State, step.State);
                    if (!differs && checkEffect && step.Accepted)
                        differs = want.Sent is E message
                            ? step.Effect.Kind != IntentKind.Send || !Equals(message, step.Effect.Value)
                            : step.Effect.Kind != IntentKind.Local;
                    if (differs)
                    {
                        if (explain || fault == Fault.None)
                        {
                            var actual = !step.Accepted ? "refused" : step.Effect.Kind == IntentKind.Send
                                ? $"send {step.Effect.Value}" : step.Effect.Kind.ToString();
                            Console.WriteLine($"  After {input}, expected {want}, got {step.State}, {actual}");
                        }
                        return path[..(j + 1)];
                    }
                    state = step.State;
                    attempted |= input.Equals(send);
                }
            }
            return null;
        }
    }
}
