using static Immutive.StateMachines.Verification.Verdict;
namespace Trial;

internal static class ReportModel
{
    public static void Run()
    {
        var a = new Text("A", ["one"]);
        var b = new Text("B", a.Lines.Add("two"));
        var machine = Reports.Define(a);
        Input[] events = [new Edit(a), new Edit(b), new Edit(new(" ", [])), new Approve(), new Withdraw(),
            new Publish(1,"inside"), new Publish(2,"outside"), new Delivered(1), new Delivered(2)];
        var model = machine.Explore(events, 32);
        var safety = model.EveryStep((state, input, step) =>
        {
            if (!step.Accepted) return step.State == state && step.Commands.IsEmpty;
            if (input is Publish p)
                return state.Phase == Phase.Approved && step.State.Phase == Phase.Publishing &&
                    step.Commands.SequenceEqual([new Publication(p.Id, p.Destination, state.Text)]);
            if (!step.Commands.IsEmpty) return false;
            if (input is Delivered d) return state.Phase == Phase.Publishing && d.Id == state.LastId &&
                step.State.Phase == Phase.Published;
            if (input is Edit e) return step.State.Phase == Phase.Draft && e.Text == step.State.Text;
            return true;
        });
        var progress = model.CanReachFromEveryState(s => s.Phase == Phase.Published);
        if (!model.IsComplete || safety.Verdict != Satisfied || progress.Verdict != Satisfied ||
            model.CanReach(s => s.Phase == Phase.Published && s.Text == b).Verdict != Satisfied)
            throw new Exception("Publication model failed");
        Console.WriteLine($"Report: {model.StateCount} states, {model.TransitionCount} steps; typed commands, edit invalidation, matching receipts and publication paths checked.");
    }
}
