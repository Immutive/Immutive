using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Decision<Phase>;

var inputs = Enum.GetValues<Command>();
var report = new StateMachine<Phase, Command>(Phase.Draft, Decide);
var model = report.Explore(inputs, maxStates: 3);
var publish = model.CanReach(s => s == Phase.Published);
Require(publish.Verdict == Verdict.Satisfied);
Require(publish.Trace.SequenceEqual([Command.Approve, Command.Publish]));
Require(model.CanReachFromEveryState(s => s == Phase.Published).Verdict == Verdict.Satisfied);
Require(model.EveryStep((before, input, result) => before != Phase.Published || !result.Accepted)
    .Verdict == Verdict.Satisfied);
Require(CheckApproval(report).Verdict == Verdict.Satisfied);
Console.WriteLine($"Report: {model.StateCount} states, {model.TransitionCount} steps, {string.Join(" -> ", publish.Trace)}");

// A design error: editing keeps an old approval. Both versions can publish.
var stale = new StateMachine<Phase, Command>(Phase.Draft, (phase, input) =>
    (phase, input) == (Phase.Approved, Command.Edit) ? Accept(phase) : Decide(phase, input));
var failure = CheckApproval(stale);
Require(failure.Verdict == Verdict.Violated);
Require(failure.Trace.SequenceEqual([Command.Approve, Command.Edit, Command.Publish]));
Require(Replay(stale, failure.Trace) == Phase.Published);
Require(Replay(report, failure.Trace) == Phase.Draft);
Require(Replay(report, [.. failure.Trace, Command.Approve, Command.Publish]) == Phase.Published);
Console.WriteLine($"Stale approval: {string.Join(" -> ", failure.Trace)}");

// Rejecting everything also satisfies the safety condition.
var blocked = new StateMachine<Phase, Command>(Phase.Draft, (_, _) => Reject("Blocked"));
Require(CheckApproval(blocked).Verdict == Verdict.Satisfied);
Require(blocked.Explore(inputs, maxStates: 3).CanReach(s => s == Phase.Published).Verdict == Verdict.Violated);

Booking.Run();

static Decision<Phase> Decide(Phase phase, Command input) => (phase, input) switch
{
    (Phase.Draft, Command.Approve) => Accept(Phase.Approved),
    (Phase.Draft or Phase.Approved, Command.Edit) => Accept(Phase.Draft),
    (Phase.Approved, Command.Publish) => Accept(Phase.Published),
    _ => Reject("Unavailable")
};

// Track one fact about the accepted commands independently of the machine's phase.
CheckResult<Command> CheckApproval(StateMachine<Phase, Command> machine)
{
    var observed = new StateMachine<(Phase Actual, bool ApprovedSinceEdit), Command>(
        (machine.Initial, false), (state, input) =>
        {
            var step = machine.Step(state.Actual, input);
            return step.Accepted
                ? Decision<(Phase, bool)>.Accept((step.State, input == Command.Approve))
                : Decision<(Phase, bool)>.Reject(step.Error!);
        });
    return observed.Explore(inputs, maxStates: 6).EveryStep((before, input, step) =>
        input != Command.Publish || !step.Accepted || before.ApprovedSinceEdit);
}

static Phase Replay(StateMachine<Phase, Command> machine, IEnumerable<Command> trace) =>
    trace.Aggregate(machine.Initial, (phase, input) => machine.Step(phase, input).State);

static void Require(bool condition)
{
    if (!condition) throw new InvalidOperationException("Unexpected verification result.");
}

enum Phase { Draft, Approved, Published }
enum Command { Approve, Edit, Publish }
