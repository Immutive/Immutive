using Immutive.StateMachines;
using Immutive.StateMachines.Verification;

namespace Trial.Legacy;

using static Trial.Legacy.ReportCommand;
using static Trial.Legacy.DeviceCommand;

// #564 at c63554b67a72a042e80eca70d1966b21cfb2a16d92746e08d28deaff2b32dac9
// docs/experiments/561-effectful-machines/
// Prototype/{Spec,Samples}.cs are snapshots with the namespace and its imports
// relocated. Candidate comes from Verification/Program.cs. The final dictionaries
// contain just the failure inputs in evidence/cover.txt, used only after checking.
internal static class Corpus
{
    private enum Fault { None, Missing, Extra, StalePayload, State, OverReject, OverAccept, History }
    private readonly record struct Caller<S>(S Value, bool Attempted = false, bool RecordedRefusal = false);

    public static void Run()
    {
        Compare(Samples.Reports, Publish, EditB, new PublishReport(Copy.A),
            [new(Phase.Published, Copy.A), new(Phase.Published, Copy.B)],
            (state, command) => state.Phase == Phase.Approved && state.Copy == command.Copy,
            e => e is Approve or EditA or EditB, (before, e, command) => e == Approve && before.Copy == command.Copy,
            new()
            {
                [Fault.Missing] = [Approve, Publish], [Fault.Extra] = [EditB],
                [Fault.StalePayload] = [EditB, Approve, Publish], [Fault.State] = [EditB],
                [Fault.OverReject] = [EditB], [Fault.OverAccept] = [Publish],
                [Fault.History] = [Publish, Approve, Publish]
            });
        Compare(Samples.Device, Start, Cancel, new StartMotor(1),
            [new(Mode.Running, 1), new(Mode.Running, 2)],
            (state, command) => state.Mode == Mode.Ready && state.Ticket == command.Ticket,
            e => e is Prepare or Cancel or Ready1 or Ready2,
            (before, e, command) => e is (Ready1 or Ready2) && before.Ticket == command.Ticket && command.Ticket == (e == Ready1 ? 1 : 2),
            new()
            {
                [Fault.Missing] = [Prepare, Ready1, Start], [Fault.Extra] = [Prepare, Cancel],
                [Fault.StalePayload] = [Prepare, Cancel, Prepare, Ready2, Start],
                [Fault.State] = [Prepare, Cancel], [Fault.OverReject] = [Prepare, Cancel],
                [Fault.OverAccept] = [Start], [Fault.History] = [Prepare, Start, Ready1, Start]
            });
    }

    private static void Compare<S, I, C>(Spec<S, I, C> spec, I send, I alternate, C firstMessage,
        S[] goals, Func<S, C, bool> authorized, Func<I, bool> relevant, Func<S, I, C, bool> matches,
        Dictionary<Fault, I[]> archived)
        where S : notnull where I : struct, Enum where C : struct
    {
        var original = spec.Compile();
        StateMachine<S, I, Intent<C>> Candidate(Fault fault, bool attempted) =>
            fault == Fault.None ? original : new(original.Initial, (state, input) =>
            {
                var step = original.Step(state, input);
                if (!step.Accepted)
                    return fault == Fault.OverAccept && input.Equals(send)
                        ? Decision<S, Intent<C>>.Accept(state, Intent<C>.Local)
                        : Decision<S, Intent<C>>.Reject(step.Error!);
                if (fault == Fault.OverReject && input.Equals(alternate))
                    return Decision<S, Intent<C>>.Reject("Injected refusal");
                var target = fault == Fault.State && input.Equals(alternate) ? state : step.State;
                var effect = fault switch
                {
                    Fault.Missing => Intent<C>.Local,
                    Fault.Extra when input.Equals(alternate) => Intent<C>.Send(firstMessage),
                    Fault.StalePayload when step.Effect.Kind == IntentKind.Send => Intent<C>.Send(firstMessage),
                    Fault.History when attempted => Intent<C>.Local,
                    _ => step.Effect
                };
                return Decision<S, Intent<C>>.Accept(target, effect);
            });

        static bool Accepted(Step<Caller<S>, C> step) => step.Accepted && !step.State.RecordedRefusal;
        static string Trace(IEnumerable<I> inputs) => string.Join(" ", inputs);
        var positives = new Dictionary<S, I[]>();
        int detected = 0;
        Console.WriteLine($"#564 {typeof(S).Name} | command checks and terminal reachability");
        foreach (var fault in Enum.GetValues<Fault>())
        {
            var fresh = Candidate(fault, false);
            var repeated = Candidate(fault, true);
            var machine = new Trial.Machine<Caller<S>, I, C>(new(spec.Initial), (caller, input) =>
            {
                var step = (caller.Attempted ? repeated : fresh).Step(caller.Value, input);
                bool remember = fault == Fault.History && input.Equals(send);
                // Only the faulty caller stores a refused attempt. Its local bookkeeping
                // succeeds even though the business event was refused. No command escapes.
                if (!step.Accepted)
                    return remember ? new(new(caller.Value, true, true))
                        : Transition<Caller<S>, C>.Reject(step.Error!);
                var next = new Caller<S>(step.State, caller.Attempted || remember);
                return step.Effect.Kind switch
                {
                    IntentKind.Local => new(next),
                    IntentKind.Send => new(next, step.Effect.Value),
                    _ => throw new InvalidOperationException("Invalid intent")
                };
            });

            var model = machine.Explore(maxStates: 128);
            if (!model.IsComplete) throw new InvalidOperationException("Incomplete exploration");
            var checks = new (string Name, CheckResult<I> Result)[]
            {
                ("count", model.EveryStep((_, input, step) =>
                    step.Commands.Length == (Accepted(step) && input.Equals(send) ? 1 : 0))),
                ("authorization", model.EveryCommand((before, input, command) =>
                    input.Equals(send) && authorized(before.Value, command))),
                ("last approval", model.TrackLast((input, step) => Accepted(step) && relevant(input))
                    .EveryCommand((last, command) =>
                        last != null && matches(last.Before.Value, last.Event, command)))
            };

            var failures = new List<string>();
            foreach (var (name, result) in checks)
            {
                if (result.Verdict == Verdict.Inconclusive) throw new InvalidOperationException(name);
                if (result.Verdict == Verdict.Satisfied) continue;
                if (Replay(result.Trace) == null) throw new InvalidOperationException($"Cannot reproduce {name}");
                failures.Add($"{name} [{Trace(result.Trace)}]");
            }
            foreach (var goal in goals)
            {
                var reach = model.CanReach(s => Equals(s.Value, goal));
                if (reach.Verdict == Verdict.Inconclusive) throw new InvalidOperationException("Unresolved goal");
                if (reach.Verdict == Verdict.Satisfied)
                {
                    if (fault == Fault.None)
                    {
                        positives.Add(goal, reach.Trace.ToArray());
                        if (Replay(reach.Trace) != null) throw new InvalidOperationException("Control diverged");
                        Console.WriteLine($"  control reaches {goal} via [{Trace(reach.Trace)}]");
                    }
                    continue;
                }
                // Unreachability has no failing input. Replay the control's successful path separately.
                if (fault == Fault.None) throw new InvalidOperationException($"Control cannot reach {goal}");
                var path = positives[goal];
                int first = Replay(path) ?? throw new InvalidOperationException($"Unexpected path to {goal}");
                failures.Add($"unreachable {goal} | control [{Trace(path)}] diverged at {first}");
            }

            if (fault == Fault.None)
            {
                if (failures.Count != 0) throw new InvalidOperationException("Control failed");
                Console.WriteLine($"  control passed | {model.StateCount} states, {model.TransitionCount} steps");
                continue;
            }
            if (failures.Count == 0) throw new InvalidOperationException($"Lost detection for {fault}");
            detected++;
            var old = archived[fault];
            if (Replay(old) != old.Length) throw new InvalidOperationException($"Changed #564 failure for {fault}");
            string findings = string.Join(" | ", failures);
            Console.WriteLine($"  {fault} | {findings} | #564 replay [{Trace(old)}]");

            // Re-run the new Step and the old candidate with its original external flag.
            // The unmutated definition is used for replay diagnostics only.
            int? Replay(IEnumerable<I> path)
            {
                var caller = machine.Initial;
                var clean = spec.Initial;
                bool attempted = false;
                int index = 0;
                int? difference = null;
                foreach (var input in path)
                {
                    index++;
                    var oldStep = (attempted ? repeated : fresh).Step(caller.Value, input);
                    var actual = machine.Step(caller, input);
                    var control = spec.Step(clean, input);
                    bool Agrees(StepResult<S, Intent<C>> other) =>
                        other.Accepted == Accepted(actual) && Equals(other.State, actual.State.Value) &&
                        (!other.Accepted || other.Effect.Kind == IntentKind.Local
                            ? actual.Commands.IsEmpty
                            : actual.Commands.Length == 1 && Equals(actual.Commands[0], other.Effect.Value));
                    if (!Agrees(oldStep)) throw new InvalidOperationException($"Adapter diverged at {input}");
                    if (!Agrees(control)) difference ??= index;
                    attempted |= input.Equals(send);
                    caller = actual.State;
                    clean = control.State;
                }
                return difference;
            }
        }
        Console.WriteLine($"  Detected {detected}/{archived.Count} before archived replays.");
    }
}
