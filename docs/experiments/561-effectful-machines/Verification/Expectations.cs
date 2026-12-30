using System.Collections.Generic;
using static Trial.ReportCommand;
using static Trial.DeviceCommand;

namespace Trial;

// Independent fixture for #564. The tables list every permitted business action.
// An omitted action must be refused, retain the state and produce no message.
internal readonly record struct Observation<S, E>(bool Accepted, S State, E? Sent = null)
    where E : struct;

internal sealed class Expectations<S, I, E>(S initial)
    where S : notnull where I : struct where E : struct
{
    private readonly Dictionary<(S, I), Observation<S, E>> allowed = new();
    internal S Initial => initial;
    internal void Allow(S before, I action, S after, E? message = null) =>
        allowed.Add((before, action), new(true, after, message));
    internal Observation<S, E> Read(S before, I action) =>
        allowed.GetValueOrDefault((before, action), new(false, before));
}

internal static class Examples
{
    internal static Expectations<Document, ReportCommand, PublishReport> Reports()
    {
        Document a = new(Phase.Draft, Copy.A), b = new(Phase.Draft, Copy.B);
        Document approvedA = new(Phase.Approved, Copy.A), approvedB = new(Phase.Approved, Copy.B);
        var rules = new Expectations<Document, ReportCommand, PublishReport>(a);
        foreach (var open in new[] { a, b, approvedA, approvedB })
        {
            rules.Allow(open, EditA, a);
            rules.Allow(open, EditB, b);
        }
        rules.Allow(a, Approve, approvedA);
        rules.Allow(b, Approve, approvedB);
        rules.Allow(approvedA, Publish, new(Phase.Published, Copy.A), new PublishReport(Copy.A));
        rules.Allow(approvedB, Publish, new(Phase.Published, Copy.B), new PublishReport(Copy.B));
        return rules;
    }

    internal static Expectations<Station, DeviceCommand, StartMotor> Device()
    {
        Station idle = new(Mode.Idle, 0), idle1 = new(Mode.Idle, 1), idle2 = new(Mode.Idle, 2);
        Station waiting1 = new(Mode.Waiting, 1), waiting2 = new(Mode.Waiting, 2);
        Station ready1 = new(Mode.Ready, 1), ready2 = new(Mode.Ready, 2);
        var rules = new Expectations<Station, DeviceCommand, StartMotor>(idle);
        rules.Allow(idle, Prepare, waiting1);
        rules.Allow(waiting1, Cancel, idle1);
        rules.Allow(waiting1, Ready1, ready1);
        rules.Allow(ready1, Cancel, idle1);
        rules.Allow(ready1, Start, new(Mode.Running, 1), new StartMotor(1));
        rules.Allow(idle1, Prepare, waiting2);
        rules.Allow(waiting2, Cancel, idle2);
        rules.Allow(waiting2, Ready2, ready2);
        rules.Allow(ready2, Cancel, idle2);
        rules.Allow(ready2, Start, new(Mode.Running, 2), new StartMotor(2));
        return rules;
    }
}
