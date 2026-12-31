using CommandExamples;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static CommandChecks.Program;
using static Immutive.StateMachines.Verification.Verdict;
using Definition = Immutive.StateMachines.Transition<CommandExamples.Report, CommandExamples.ReportEvent, CommandExamples.Publication>;

namespace CommandChecks;

internal static class ReportChecks
{
    private static readonly Definition Original = Reports.Define("A");
    private static readonly ReportEvent[] Events =
    [
        new Edit("B"), new Edit("A"), new Edit(" "), new Approve(), new Withdraw(),
        new Publish(1, "inside"), new Publish(2, "outside"), new Delivered(1), new Delivered(2)
    ];

    private enum Fault { None, KeepApproval, RejectAll, FreezeDraft, NoCommand, Duplicate,
        WrongDestination, StaleText, WrongReceipt, AcceptDuplicateReceipt, EditInFlight }

    private static Definition Candidate(Fault fault) => fault == Fault.None ? Original :
        new(Original.Initial, (s, e) =>
        {
            if (fault == Fault.RejectAll || fault == Fault.FreezeDraft && s.Phase == Phase.Draft && e is Edit)
                return Decision<Report, Publication>.Reject("Disabled");
            if (fault == Fault.AcceptDuplicateReceipt && s.Phase == Phase.Published && e is Delivered d && d.Id == s.LastId)
                return new(s);
            if (fault == Fault.EditInFlight && s.Phase == Phase.Publishing && e is Edit { Text: "B" })
                return new(s with { Text = "B" });
            var r = Original.Step(s, fault == Fault.WrongReceipt && e is Delivered ? new Delivered(s.LastId) : e);
            if (!r.Accepted) return Decision<Report, Publication>.Reject(r.Error!);
            if (fault == Fault.KeepApproval && e is Edit) return new(r.State with { Phase = s.Phase });
            if (r.Commands is [var c])
            {
                if (fault == Fault.NoCommand) return new(r.State);
                if (fault == Fault.Duplicate) return new(r.State, c, c);
                if (fault == Fault.WrongDestination) return new(r.State, c with { Destination = "other" });
                if (fault == Fault.StaleText) return new(r.State, c with { Text = "A" });
            }
            return new(r.State, r.Commands);
        });

    private static bool Complete(Report state) => state.Phase == Phase.Published;
    private static bool Alternative(Report state) => Complete(state) && state.Text == "B";

    internal static void Run()
    {
        var original = Original.Explore(Events, maxStates: 32);
        var witness = original.CanReach(Alternative);
        Require(original.IsComplete && original.StateCount == 12 && original.TransitionCount == 108 &&
            witness.Verdict == Satisfied, "Report control");
        var invalid = Original.Start().Handle(new Edit(" "));
        Require(!invalid.Accepted && invalid.Version == 0 && invalid.State == Original.Initial &&
            invalid.Commands.IsEmpty, "Invalid edit changed the report");
        int first = 0, extended = 0;
        foreach (var fault in Enum.GetValues<Fault>())
        {
            var rule = Candidate(fault);
            var model = rule.Explore(Events, maxStates: 32);
            var approval = rule.Explore(Events, initialMemory: "", remember: (approved, e, r) =>
                !r.Accepted ? approved : e switch
                {
                    Approve => r.State.Text,
                    Edit or Withdraw => "",
                    _ => approved
                }, maxStates: 64);
            bool detected = false;
            Check("approval", approval.EveryCommand((before, _, c) => c.Text == before.Memory),
                fault is Fault.KeepApproval or Fault.StaleText);
            Check("routing", model.EveryStep((_, e, r) => r.Accepted && e is Publish p
                ? r.Commands is [var c] && c.Id == p.Id && c.Destination == p.Destination : r.Commands.IsEmpty),
                fault is Fault.NoCommand or Fault.Duplicate or Fault.WrongDestination);
            Check("correlation", model.EveryStep((s, e, r) => !r.Accepted || e is not Delivered d || d.Id == s.LastId),
                fault == Fault.WrongReceipt);
            Check("path", model.CanReachFromEveryState(Complete), fault == Fault.RejectAll);
            Check("content", model.CanReach(Alternative), fault == Fault.RejectAll);
            if (detected) first++;

            // These three requirements were added only after examining the misses in #568.
            Check("initial access", model.EveryStep((_, e, r) =>
                e is not Edit || !r.Accepted || rule.Step(rule.Initial, e).Accepted), fault == Fault.FreezeDraft);
            Check("terminal", model.EveryStep((s, _, r) => !Complete(s) || !r.Accepted),
                fault == Fault.AcceptDuplicateReceipt);
            Check("stable", model.EveryStep((s, _, r) => s.Phase != Phase.Publishing || s.Text == r.State.Text),
                fault == Fault.EditInFlight);
            if (detected) extended++;

            void Check(string name, CheckResult<ReportEvent> result, bool expected)
            {
                Require(result.Verdict == (expected ? Violated : Satisfied), $"{fault} {name}");
                if (!expected) return;
                detected = true;
                // For lost reachability use a positive control. For access, retry that edit directly.
                IEnumerable<ReportEvent> trace = name switch
                {
                    "path" or "content" => witness.Trace,
                    "initial access" => [result.Trace[^1]],
                    _ => result.Trace
                };
                Replay(Original, rule, trace, $"{fault} {name}");
            }
        }
        Require(first == 7 && extended == 10, "Changed report fault coverage");
        Console.WriteLine($"#568 report faults: {first}/10, {extended}/10 after three additional requirements");

        // A closed graph can still omit a required reply. Other reports can complete.
        var partial = Original.Explore(Events[..^1], maxStates: 32);
        var stuck = partial.CanReachFromEveryState(Complete);
        Require(partial.IsComplete && partial.CanReach(Complete).Verdict == Satisfied && stuck.Verdict == Violated &&
            stuck.Trace is [Approve, Publish { Id: 2 }], "Missing Delivered(2)");
        Require(DeliveryPath(Original, false) == Satisfied && DeliveryPath(Original, true) == Violated &&
            DeliveryPath(Candidate(Fault.NoCommand), false) == Violated, "Delivery assumptions");
    }

    // The application supplies one reply per issued command and can optionally lose it.
    // Free-standing Delivered events above would mask the missing command in the path check.
    private sealed record Lost : ReportEvent;

    private static Verdict DeliveryPath(Definition rule, bool allowLoss)
    {
        var system = new Transition<(Report Report, long Pending), ReportEvent>((rule.Initial, 0), (s, e) =>
        {
            if (e is Lost && allowLoss) return Decision<(Report, long)>.Accept((s.Report, 0));
            if (e is Delivered d && d.Id != s.Pending) return Decision<(Report, long)>.Reject("No reply");
            var step = rule.Step(s.Report, e);
            if (!step.Accepted) return Decision<(Report, long)>.Reject(step.Error!);
            long pending = step.Commands.IsEmpty ? 0 : step.Commands.Single().Id;
            return Decision<(Report, long)>.Accept((step.State, pending));
        });
        return system.Explore([.. Events, new Lost()], maxStates: 32)
            .CanReachFromEveryState(s => Complete(s.Report)).Verdict;
    }
}
