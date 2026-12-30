using Trial;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;

namespace Usage;

internal static class Checks
{
    sealed record Unknown : ReportInput;
    public static void Run(bool measure)
    {
        var reports = Workflows.Reports;
        var device = Workflows.Device(2);
        var reportMapping = new Dictionary<ReportCommand,ReportInput>
        {
            [ReportCommand.EditA] = new Edit("A"), [ReportCommand.EditB] = new Edit("B"),
            [ReportCommand.Approve] = new Approve(), [ReportCommand.Publish] = new Publish("team")
        };
        var deviceMapping = new Dictionary<DeviceCommand,DeviceInput>
        {
            [DeviceCommand.Prepare] = new Prepare(), [DeviceCommand.Cancel] = new Cancel(),
            [DeviceCommand.Ready1] = new Ready(1), [DeviceCommand.Ready2] = new Ready(2), [DeviceCommand.Start] = new Start()
        };
        Compare(reports, Handwritten.Reports, reportMapping.Values.ToArray(), 6, measure);
        Compare(device, Handwritten.Device(2), deviceMapping.Values.ToArray(), 9, measure);
        static Report Convert(Document s) => new(s.Phase, s.Copy.ToString());
        var reportsEqual = Samples.Reports.Explore(6).EveryStep((s, i, expected) =>
        {
            var actual = reports.Step(Convert(s), reportMapping[i]);
            return actual.Accepted == expected.Accepted && actual.State == Convert(expected.State)
                && (!actual.Accepted || (actual.Effect.Kind == expected.Effect.Kind &&
                    (actual.Effect.Kind != IntentKind.Send || actual.Effect.Value ==
                        new Publication("team", expected.Effect.Value.Copy.ToString()))));
        });
        var devicesEqual = Samples.Device.Explore(9).EveryStep((s, i, expected) =>
            device.Step(s, deviceMapping[i]).Equals(expected));
        Require(reportsEqual.Verdict == Verdict.Satisfied && devicesEqual.Verdict == Verdict.Satisfied);
        Require(device.Explore(deviceMapping.Values.ToArray(), 9).TransitionCount == 45);
        Require(!reports.Step(reports.Initial, new Unknown()).Accepted);
        Throws(() => reports.KindOf(null!));
        Throws(() => reports.On<Approve>((_,_) => true, (s,_) => s));
        Throws(() => reports.On<ReportInput>((_,_) => true, (s,_) => s));
        Throws(() => reports.Explore([new Approve(), new Publish("team")], 2));
        var outside = Workflows.Device(100);
        var waiting = new Station(Mode.Waiting, 43);
        Require(!outside.Step(waiting, new Ready(42)).Accepted);
        var ready = outside.Step(waiting, new Ready(43));
        Require(ready.Accepted && outside.Step(ready.State, new Start()).Effect.Value.Ticket == 43);
        // Every type is present, but not every value. No transition can reach Ready(2) with this set.
        var partial = device.Explore([new Prepare(), new Ready(1), new Start(), new Cancel()], 9);
        Require(partial.IsComplete && partial.CanReach(s => s == new Station(Mode.Ready, 2)).Verdict == Verdict.Violated);
        var all = device.Explore(deviceMapping.Values.ToArray(), 9);
        Require(all.CanReach(s => s == new Station(Mode.Ready, 2)).Verdict == Verdict.Satisfied);
        Console.WriteLine("Typed vs enum: 24 report and 45 device steps matched. Ticket 43 succeeded, stale 42 refused.");
        Console.WriteLine("All types present but Ready(2) omitted: closed graph misses a reachable state.");
    }

    static void Compare<S,I,E>(Commands<S,I,E> spec, StateMachine<S,I,Intent<E>> baseline,
        I[] inputs, int states, bool measure) where S:notnull where I:class where E:notnull
    {
        var pairs = new List<(S State,I Input)>();
        var graph = spec.Explore(inputs, states);
        var checkedSteps = graph.EveryStep((before, input, result) =>
        {
            pairs.Add((before, input));
            return result.Equals(baseline.Step(before, input));
        });
        Require(Equals(spec.Initial, baseline.Initial) && graph.StateCount == states &&
            pairs.Count == states * inputs.Length && checkedSteps.Verdict == Verdict.Satisfied);
        Console.WriteLine($"{typeof(S).Name}: {pairs.Count} typed steps match handwritten decisions.");
        if (measure) Measurement.Run(spec, baseline, pairs);
    }

    static void Throws(Action test)
    {
        try { test(); }
        catch (ArgumentException) { return; }
        throw new Exception("Missing diagnostic");
    }
    static void Require(bool condition)
    {
        if (!condition) throw new Exception("Typed rule check failed.");
    }
}
