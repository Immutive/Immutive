using static Trial.ReportModel;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Verification.Verdict;
using Definition = Trial.Machine<Trial.Report, Trial.Input, Trial.Publication>;

namespace Trial;

internal static class ReportChecks
{
    private static readonly Text A = new("A", ["one"]);
    private static readonly Text B = new("B", A.Lines.Add("two"));
    private static readonly Input[] Events =
    [
        new Edit(B), new Edit(A), new Edit(new(" ", [])), new Approve(), new Withdraw(),
        new Publish(1, "inside"), new Publish(2, "outside"), new Delivered(1), new Delivered(2)
    ];
    private static readonly Definition Original = Reports.Define(A);

    private enum Fault { None, KeepApproval, RejectAll, FreezeDraft, NoCommand, Duplicate,
        WrongDestination, StaleText, WrongReceipt, AcceptDuplicateReceipt, EditInFlight }

    // Test-only perturbations of the very same definition.
    private static Definition Candidate(Fault fault) => fault == Fault.None ? Original :
        new(Original.Initial, (s, e) =>
        {
            if (fault == Fault.RejectAll || fault == Fault.FreezeDraft && s.Phase == Phase.Draft && e is Edit)
                return Transition<Report,Publication>.Reject("disabled");
            if (fault == Fault.AcceptDuplicateReceipt && s.Phase == Phase.Published && e is Delivered d && d.Id == s.LastId)
                return new(s);
            if (fault == Fault.EditInFlight && s.Phase == Phase.Publishing && e is Edit { Text: var text } && text == B)
                return new(s with { Text = text });
            var r = Original.Step(s, fault == Fault.WrongReceipt && e is Delivered ? new Delivered(s.LastId) : e);
            if (!r.Accepted) return Transition<Report,Publication>.Reject(r.Error!);
            if (fault == Fault.KeepApproval && e is Edit)
                return new(r.State with { Phase = s.Phase });
            if (r.Commands is [var c])
            {
                if (fault == Fault.NoCommand) return new(r.State);
                if (fault == Fault.Duplicate) return new(r.State, c, c);
                if (fault == Fault.WrongDestination) return new(r.State, c with { Destination = "other" });
                if (fault == Fault.StaleText) return new(r.State, c with { Text = A });
            }
            return new(r.State, r.Commands);
        });

    public static void Run()
    {
        Console.WriteLine("#568 Report | approval, routing, correlation, completion, alternative content");
        var original = Original.Explore(Events);
        var d = original.Diagnostics;
        if (original.StateCount != 12 || original.TransitionCount != 108 || d.NoAcceptedEvent.Length != 4 ||
            d.ConstraintRejections != 4 || d.FirstConstraintTrace is not [Edit] ||
            d.NeverAccepted is not [Edit] || d.Commands == 0)
            throw new Exception("Unexpected control observations");
        Console.WriteLine($"  diagnostics: {original.StateCount} states, {original.TransitionCount} steps, " +
            $"{d.Commands} commands, {d.NoAcceptedEvent.Length} states with no accepted event (completed), " +
            $"{d.ConstraintRejections} constraint rejections, {d.NeverAccepted.Length} input never accepted (invalid edit)");

        int hits = 0, extendedHits = 0;
        foreach (var fault in Enum.GetValues<Fault>())
        {
            var machine = Candidate(fault);
            var model = fault == Fault.None ? original : machine.Explore(Events);
            var properties = Requirements(model, B);
            if (!model.IsComplete || properties.Any(p => p.Check.Verdict == Inconclusive))
                throw new Exception($"Unresolved: {fault}");
            var failed = properties.Where(p => p.Check.Verdict == Violated).ToArray();
            string[] expected = fault switch
            {
                Fault.KeepApproval or Fault.StaleText => ["approval"],
                Fault.NoCommand or Fault.Duplicate or Fault.WrongDestination => ["routing"],
                Fault.WrongReceipt => ["correlation"],
                Fault.RejectAll => ["path", "content"],
                _ => []
            };
            if (!failed.Select(f => f.Name).SequenceEqual(expected))
                throw new Exception($"Changed detection: {fault} {string.Join(",", failed.Select(x => x.Name))}");
            if (failed.Length > 0) ++hits;
            var result = fault == Fault.None ? "control" : failed.Length == 0 ? "initially missed" : "detected";
            Console.WriteLine($"  {fault}: {result}, commands={model.Diagnostics.Commands}, " +
                $"never accepted={model.Diagnostics.NeverAccepted.Length}");
            foreach (var (name, check) in failed)
            {
                var trace = check.Trace;
                if (name is "path" or "content")
                {
                    // The absence of a path has no failing final transition. Compare a positive witness.
                    var witness = original.CanReach(s => Complete(s) && s.Text == B);
                    if (witness.Verdict != Satisfied || !Complete(Replay(Original, witness.Trace).State)
                        || Complete(Replay(machine, witness.Trace).State))
                        throw new Exception("Lost positive control");
                    Console.WriteLine($"    {name}: unreachable; control [{Show(witness.Trace)}]");
                }
                else
                {
                    if (!Replay(machine, trace).Failures.Contains(name) || Replay(Original, trace).Failures.Count != 0)
                        throw new Exception($"Invalid counterexample: {name}");
                    Console.WriteLine($"    {name}: [{Show(trace)}]");
                }
            }

            var followUp = AdditionalRequirements(machine, model);
            string? added = fault switch
            {
                Fault.FreezeDraft => "initial access", Fault.AcceptDuplicateReceipt => "terminal",
                Fault.EditInFlight => "stable", _ => null
            };
            foreach (var (name, check) in followUp)
            {
                if (check.Verdict != (name == added ? Violated : Satisfied))
                    throw new Exception($"Unexpected follow-up: {fault} {name}");
                if (check.Verdict != Violated) continue;
                if (!Replay(machine, check.Trace).Failures.Contains(name) || Replay(Original, check.Trace).Failures.Count != 0)
                    throw new Exception($"Failed follow-up replay: {name}");
                Console.WriteLine($"    follow-up {name}: [{Show(check.Trace)}]");
            }
            if (failed.Length > 0 || followUp.Any(p => p.Check.Verdict == Violated)) ++extendedHits;

            // Separately retained positive and negative examples. Not counted as discoveries above.
            Input[]? gap = fault switch
            {
                Fault.FreezeDraft => [new Edit(B)],
                Fault.AcceptDuplicateReceipt => [new Approve(), Events[5], Events[7], Events[7]],
                Fault.EditInFlight => [new Approve(), Events[5], new Edit(B)],
                _ => null
            };
            if (gap != null)
            {
                var control = Replay(Original, gap);
                var actual = Replay(machine, gap);
                if (actual.Accepted == control.Accepted || actual.Failures.Any(f => f != added))
                    throw new Exception("Gap no longer discriminates");
                Console.WriteLine($"    separate regression: [{Show(gap)}], " +
                    $"expected accepted={control.Accepted}, observed={actual.Accepted}");
            }
        }
        Console.WriteLine($"  Detected {hits}/{Enum.GetValues<Fault>().Length - 1} with five properties, {extendedHits}/10 with three post-hoc requirements. Archived replays excluded.");
        // Replace free-standing confirmations with FIFO replies caused by real commands.
        foreach (var (fault, loss) in new[] { (Fault.None, false), (Fault.None, true), (Fault.NoCommand, false) })
        {
            var path = Candidate(fault).CompletionPath(Events.Where(e => e is not Delivered),
                c => new Delivered(c.Id), Complete, loss, capacity: 1);
            if (path.Verdict != (!loss && fault == Fault.None ? Satisfied : Violated))
                throw new Exception("Wrong response assumption");
            Console.WriteLine($"  FIFO {fault} loss={loss} path={path.Verdict} [{string.Join(" -> ", path.Trace)}]");
        }
        var incompleteAlphabet = Original.Explore(Events[..^1]);
        var stuck = incompleteAlphabet.CanReachFromEveryState(Complete);
        if (!incompleteAlphabet.IsComplete || incompleteAlphabet.CanReach(Complete).Verdict != Satisfied ||
            stuck.Verdict != Violated || Replay(Original, stuck.Trace).State is not { Phase: Phase.Publishing, LastId: 2 })
            throw new Exception("Missing reply masked");
        Console.WriteLine($"  omit Delivered(2): closed, target reachable, no path from [{Show(stuck.Trace)}]");
    }

    private static string Show(IEnumerable<Input> trace) => string.Join(" -> ", trace.Select(e => e switch
    {
        Edit x => $"Edit({x.Text.Title})", Publish x => $"Publish({x.Id})", Delivered x => $"Delivered({x.Id})",
        _ => e.GetType().Name
    }));

    private static (Report State, bool Accepted, HashSet<string> Failures) Replay(Definition machine, IEnumerable<Input> trace)
    {
        Text? approved = null;
        var state = machine.Initial;
        bool accepted = false;
        var failures = new HashSet<string>();
        foreach (var e in trace)
        {
            var r = machine.Step(state, e);
            if (e is Edit && r.Accepted && !machine.Step(machine.Initial, e).Accepted) failures.Add("initial access");
            if (Complete(state) && r.Accepted) failures.Add("terminal");
            if (state.Phase == Phase.Publishing && r.State.Text != state.Text) failures.Add("stable");
            if (!Routing(state, e, r)) failures.Add("routing");
            if (!Correlation(state, e, r)) failures.Add("correlation");
            if (r.Commands.Any(c => c.Text != approved)) failures.Add("approval");
            if (r.Accepted && e is Approve) approved = state.Text;
            if (r.Accepted && e is Edit or Withdraw) approved = null;
            accepted = r.Accepted;
            state = r.State;
        }
        return (state, accepted, failures);
    }
}
