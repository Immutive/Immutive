using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using Trial;
using Usage;
using static Immutive.StateMachines.ExecutionStatus;
using MachineUnderTest = Immutive.StateMachines.StateMachine<Usage.Report, Usage.ReportInput, Trial.Intent<Usage.Publication>>;
using DecisionUnderTest = Immutive.StateMachines.Decision<Usage.Report, Trial.Intent<Usage.Publication>>;

// A single in-memory test receiver, not a durable delivery guarantee.
internal sealed class Publisher(bool loseReply = false) : IReceiver<Publication>
{
    public ReceiverContract Contract => default;
    public List<(RequestKey, Publication)> Ledger { get; } = [];
    public EffectOutcome Apply(RequestKey key, Publication publication, CancellationToken token)
    {
        Ledger.Add((key, publication));
        return loseReply ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }
}

internal static class Controls
{
    public static async Task LostReply(Commands<Report, ReportInput, Publication> machine)
    {
        using var journal = new OperationJournal<Report, ReportInput, Intent<Publication>>("report-8", machine.Initial);
        var publisher = new Publisher(loseReply: true);
        var run = machine.Bind("reports/v1", journal, publisher);
        if (run.Execute("approve", 0, new Approve()).Status != Completed ||
            (await run.ExecuteAsync("publish", 1, new Publish("社内"))).Status != Uncertain ||
            run.Execute("edit", 1, new Edit("B")).Status != Busy ||
            run.Resume("publish").Status != NeedsReview ||
            run.Current.State.Phase != Phase.Approved || run.Current.PendingRequestId != "publish" ||
            publisher.Ledger.Count != 1)
            throw new Exception("Uncertain result was lost or retried.");
        Console.WriteLine("Reply lost: Uncertain, Busy, NeedsReview. Still Approved, one call.");
    }

    public static void Counterexample(MachineUnderTest rules)
    {
        // Test-only defect: retain the previous phase when editing the document.
        var broken = new MachineUnderTest(rules.Initial, (before, input) =>
        {
            var step = rules.Step(before, input);
            if (!step.Accepted) return DecisionUnderTest.Reject(step.Error!);
            var next = input is Edit ? step.State with { Phase = before.Phase } : step.State;
            return DecisionUnderTest.Accept(next, step.Effect);
        });
        var violation = Properties.Check(broken).Safety;
        if (violation.Verdict != Verdict.Violated ||
            !violation.Trace.SequenceEqual([new Approve(), new Edit("B"), new Publish("社内")]))
            throw new Exception("Missed stale approval.");
        Console.WriteLine($"Stale approval: {violation.Verdict}. {string.Join(" -> ", violation.Trace)}");

        var rejectAll = new MachineUnderTest(rules.Initial, (_, _) => DecisionUnderTest.Reject("Closed"));
        var stuck = Properties.Check(rejectAll);
        var limited = Properties.Check(rules, limit: 1);
        if (stuck.Safety.Verdict != Verdict.Satisfied || stuck.Progress.Verdict != Verdict.Violated ||
            limited.Safety.Verdict != Verdict.Inconclusive || limited.Progress.Verdict != Verdict.Inconclusive)
            throw new Exception("Vacuous or incomplete check.");
        Console.WriteLine("Reject all: publication path Violated. One-state budget: Inconclusive.");
    }
}
