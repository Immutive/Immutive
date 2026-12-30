using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Decision<Phase>;
using static Immutive.StateMachines.Verification.Verdict;

var report = new StateMachine<Phase, Command>(Phase.Draft, Decide);
var model = Check(report);
var publish = model.CanReach(s => s.State == Phase.Published);
Require(publish.Verdict == Satisfied && publish.Trace.SequenceEqual([Command.Approve, Command.Publish]));
Require(model.CanReachFromEveryState(s => s.State == Phase.Published).Verdict == Satisfied);
Require(model.EveryStep(ApprovedPublication).Verdict == Satisfied);
Require(model.EveryStep(AvailableCommands).Verdict == Satisfied);
Console.WriteLine($"Report: {model.StateCount} states, {model.TransitionCount} steps, {string.Join(" -> ", publish.Trace)}");

// Editing keeps a stale approval. The phase alone cannot distinguish these histories.
var stale = new StateMachine<Phase, Command>(Phase.Draft, (phase, input) =>
    (phase, input) == (Phase.Approved, Command.Edit) ? Accept(phase) : Decide(phase, input));
var failure = Check(stale).EveryStep(ApprovedPublication);
Require(failure.Verdict == Violated);
Require(failure.Trace.SequenceEqual([Command.Approve, Command.Edit, Command.Publish]));
Require(Replay(stale, failure.Trace) == Phase.Published);
Require(Replay(report, failure.Trace) == Phase.Draft);
Require(Replay(report, [.. failure.Trace, Command.Approve, Command.Publish]) == Phase.Published);
Console.WriteLine($"Stale approval: {string.Join(" -> ", failure.Trace)}");

// Rejecting everything satisfies the prohibition but fails both positive requirements.
var blocked = Check(new(Phase.Draft, (_, _) => Reject("Blocked")));
Require(blocked.EveryStep(ApprovedPublication).Verdict == Satisfied);
Require(blocked.CanReach(s => s.State == Phase.Published).Verdict == Violated);
Require(blocked.EveryStep(AvailableCommands).Verdict == Violated);

// Even a machine that can publish may reject a legitimate edit.
var frozen = Check(new(Phase.Draft, (phase, input) =>
    (phase, input) == (Phase.Draft, Command.Edit) ? Reject("Frozen") : Decide(phase, input)));
Require(frozen.CanReach(s => s.State == Phase.Published).Verdict == Satisfied);
var unavailable = frozen.EveryStep(AvailableCommands);
Require(unavailable.Verdict == Violated && unavailable.Trace.SequenceEqual([Command.Edit]));

Booking.Run();

static Decision<Phase> Decide(Phase phase, Command input) => (phase, input) switch
{
    (Phase.Draft, Command.Approve) => Accept(Phase.Approved),
    (Phase.Draft or Phase.Approved, Command.Edit) => Accept(Phase.Draft),
    (Phase.Approved, Command.Publish) => Accept(Phase.Published),
    _ => Reject("Unavailable")
};

// Observe accepted commands independently of the implementation's approval flag.
static StateSpace<(Phase State, bool Memory), Command, StepResult<Phase>> Check(StateMachine<Phase, Command> machine) =>
    machine.Explore(Enum.GetValues<Command>(), initialMemory: false,
        remember: (approved, input, step) => step.Accepted ? input == Command.Approve : approved,
        maxStates: 6);

static bool ApprovedPublication((Phase State, bool Approved) before, Command input, StepResult<Phase> step)
{
    bool publishing = step.Accepted && input == Command.Publish;
    bool entersPublished = before.State != Phase.Published && step.State == Phase.Published;
    return entersPublished == publishing && (!publishing || before.Approved);
}

static bool AvailableCommands((Phase State, bool Approved) before, Command input, StepResult<Phase> step)
{
    if (before.State == Phase.Published) return !step.Accepted;
    bool allowed = input switch
    {
        Command.Edit => true,
        Command.Approve => !before.Approved,
        Command.Publish => before.Approved,
        _ => false
    };
    return step.Accepted == allowed;
}

static Phase Replay(StateMachine<Phase, Command> machine, IEnumerable<Command> trace) =>
    trace.Aggregate(machine.Initial, (phase, input) => machine.Step(phase, input).State);

static void Require(bool condition)
{
    if (!condition) throw new InvalidOperationException("Unexpected verification result.");
}

enum Phase { Draft, Approved, Published }
enum Command { Approve, Edit, Publish }
