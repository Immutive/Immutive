using CommandExamples;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Verification.Verdict;

// A command describes work for the caller. Only a later event confirms the outcome.
var reports = Reports.Define("Draft");
var report = reports.Start();
var edit = report.Handle(new Edit("Final"));
var approval = report.Handle(new Approve());
var publication = report.Handle(new Publish(1, "staff"));
if (!edit.Accepted || !approval.Accepted || !approval.Commands.IsEmpty ||
    publication.State.Phase != Phase.Publishing || publication.Commands.Length != 1)
    throw new InvalidOperationException("Expected one pending publication.");
foreach (var command in publication)
{
    Console.WriteLine($"v{publication.Version} {publication.State.Phase} {command.Text} for {command.Destination}");
    var receipt = report.Handle(new Delivered(command.Id)); // Simulated response from the destination.
    Console.WriteLine($"v{receipt.Version} {receipt.State.Phase}");
}

// Check every emitted text against the last approval, including edits after approval.
ReportEvent[] events = [new Edit("Final"), new Approve(), new Withdraw(), new Publish(1, "staff"), new Delivered(1)];
var checkedReports = reports.Explore(events, initialMemory: "", remember: (approved, e, step) =>
    !step.Accepted ? approved : e switch
    {
        Approve => step.State.Text,
        Edit or Withdraw => "",
        _ => approved
    }, maxStates: 32);
var content = checkedReports.EveryCommand((before, _, c) => c.Text == before.Memory);
var completion = checkedReports.CanReachFromEveryState(s => s.State.Phase == Phase.Published);
if (content.Verdict != Satisfied || completion.Verdict != Satisfied || report.Current.State.Phase != Phase.Published)
    throw new InvalidOperationException("Check the publication rule and the supplied events.");
Console.WriteLine($"Approved text {content.Verdict}, path to publication {completion.Verdict}");

// A later caller can request a stop while the first command is still outstanding.
var drive = DriveControl.Rules.Start();
var start = drive.Handle(new StartRequested(1));
var stop = drive.Handle(new Emergency());
var late = drive.Handle(new Started(1));
// The simulated device has applied Stop and fenced all Start commands through this ticket.
// Rejecting a late reply alone cannot keep a delayed command from starting the device.
var stopped = drive.Handle(new Stopped(1));
if (late.Accepted || late.Version != stop.Version || stopped.State.Mode != Mode.Latched)
    throw new InvalidOperationException("A late start must not cancel a stop.");
Console.WriteLine($"{start.Commands.Single()} then {stop.Commands.Single()}, late reply accepted={late.Accepted}");

// Each emergency advances the trip number. A short witness can survive a state limit.
Signal[] signals = [new StartRequested(1), new Emergency(), new Started(1), new Stopped(1)];
var prefix = DriveControl.Rules.Explore(signals, maxStates: 16);
var overlap = prefix.CanReach(s => s.Mode == Mode.Stopping);
var allStops = prefix.EveryCommand((s, _, c) => c.Motion != Motion.Stop || c.Ticket == s.Ticket);
if (overlap.Verdict != Satisfied || allStops.Verdict != Inconclusive)
    throw new InvalidOperationException("Expected an interruptible start and an incomplete search.");
Console.WriteLine($"Stopping reachable via {string.Join(" -> ", overlap.Trace)}, stop tickets {allStops.Verdict}");
