using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Decision<Phase>;
using static Immutive.StateMachines.Verification.Verdict;

var report = new Transition<Phase, Event>(Phase.Draft, Decide);
var model = Check(report);
var publish = model.CanReach(s => s.State == Phase.Published);
Require(publish.Verdict == Satisfied && publish.Trace.SequenceEqual([Event.Approve, Event.Publish]));
Require(model.CanReachFromEveryState(s => s.State == Phase.Published).Verdict == Satisfied);
Require(model.EveryStep(ApprovedPublication).Verdict == Satisfied);
Require(model.EveryStep(AvailableEvents).Verdict == Satisfied);
Console.WriteLine($"Report: {model.StateCount} states, {model.TransitionCount} steps, {string.Join(" -> ", publish.Trace)}");

// Editing keeps a stale approval. The phase alone cannot distinguish these histories.
var stale = new Transition<Phase, Event>(Phase.Draft, (phase, input) =>
    (phase, input) == (Phase.Approved, Event.Edit) ? Accept(phase) : Decide(phase, input));
var failure = Check(stale).EveryStep(ApprovedPublication);
Require(failure.Verdict == Violated);
Require(failure.Trace.SequenceEqual([Event.Approve, Event.Edit, Event.Publish]));
Require(Replay(stale, failure.Trace) == Phase.Published);
Require(Replay(report, failure.Trace) == Phase.Draft);
Require(Replay(report, [.. failure.Trace, Event.Approve, Event.Publish]) == Phase.Published);
Console.WriteLine($"Stale approval: {string.Join(" -> ", failure.Trace)}");

// Rejecting everything satisfies the prohibition but fails both positive requirements.
var blocked = Check(new(Phase.Draft, (_, _) => Reject("Blocked")));
Require(blocked.EveryStep(ApprovedPublication).Verdict == Satisfied);
Require(blocked.CanReach(s => s.State == Phase.Published).Verdict == Violated);
Require(blocked.EveryStep(AvailableEvents).Verdict == Violated);

// Even a transition that can publish may reject a legitimate edit.
var frozen = Check(new(Phase.Draft, (phase, input) =>
    (phase, input) == (Phase.Draft, Event.Edit) ? Reject("Frozen") : Decide(phase, input)));
Require(frozen.CanReach(s => s.State == Phase.Published).Verdict == Satisfied);
var unavailable = frozen.EveryStep(AvailableEvents);
Require(unavailable.Verdict == Violated && unavailable.Trace.SequenceEqual([Event.Edit]));

Booking.Run();

static Decision<Phase> Decide(Phase phase, Event input) => (phase, input) switch
{
    (Phase.Draft, Event.Approve) => Accept(Phase.Approved),
    (Phase.Draft or Phase.Approved, Event.Edit) => Accept(Phase.Draft),
    (Phase.Approved, Event.Publish) => Accept(Phase.Published),
    _ => Reject("Unavailable")
};

// Observe accepted events independently of the implementation's approval flag.
static StateSpace<(Phase State, bool Memory), Event, StepResult<Phase>> Check(Transition<Phase, Event> transition) =>
    transition.Explore(Enum.GetValues<Event>(), initialMemory: false,
        remember: (approved, input, step) => step.Accepted ? input == Event.Approve : approved,
        maxStates: 6);

static bool ApprovedPublication((Phase State, bool Approved) before, Event input, StepResult<Phase> step)
{
    bool publishing = step.Accepted && input == Event.Publish;
    bool entersPublished = before.State != Phase.Published && step.State == Phase.Published;
    return entersPublished == publishing && (!publishing || before.Approved);
}

static bool AvailableEvents((Phase State, bool Approved) before, Event input, StepResult<Phase> step)
{
    if (before.State == Phase.Published) return !step.Accepted;
    bool allowed = input switch
    {
        Event.Edit => true,
        Event.Approve => !before.Approved,
        Event.Publish => before.Approved,
        _ => false
    };
    return step.Accepted == allowed;
}

static Phase Replay(Transition<Phase, Event> transition, IEnumerable<Event> trace) =>
    trace.Aggregate(transition.Initial, (phase, input) => transition.Step(phase, input).State);

static void Require(bool condition)
{
    if (!condition) throw new InvalidOperationException("Unexpected verification result.");
}

enum Phase { Draft, Approved, Published }
enum Event { Approve, Edit, Publish }
