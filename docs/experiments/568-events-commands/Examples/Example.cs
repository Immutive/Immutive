namespace Trial;

internal static class Example
{
    public static async Task Run()
    {
        var instance = DriveControl.Machine.CreateInstance();
        var first = instance.Handle(new StartRequested(1));
        var start = await instance.ReadAsync();
        // A handler has taken the command. Its confirmation has not arrived yet.
        var second = instance.Handle(new Emergency());
        var stop = await instance.ReadAsync();
        var late = instance.Handle(new Started(1));
        var last = instance.Handle(new Stopped(1));

        if (first.State.Mode != Mode.Starting || second.State.Mode != Mode.Stopping ||
            start.Commands.Single() != new MotorCommand(Motion.Start, 1) ||
            stop.Commands.Single() != new MotorCommand(Motion.Stop, 1) ||
            late.Accepted || last.State.Mode != Mode.Latched || last.Version != 3)
            throw new Exception("Stop interleaving");
        Console.WriteLine($"Drive: {first.State.Mode} -> {second.State.Mode} -> {last.State.Mode}. Late completion refused.");

        var original = new Text("A", ["original"]);
        var revised = original with { Title = "B", Lines = original.Lines.Add("revision") };
        var report = Reports.Define(original).CreateInstance();
        if (!report.Handle(new Approve()).Accepted || !report.Handle(new Edit(revised)).Accepted ||
            report.Handle(new Publish(1, "team")).Accepted || report.TryRead(out _))
            throw new Exception("Unapproved publication");
        report.Handle(new Approve());
        report.Handle(new Publish(42, "team"));
        var publication = (await report.ReadAsync()).Commands.Single();
        if (report.Handle(new Delivered(41)).Accepted || report.Handle(new Edit(original)).Accepted ||
            report.Snapshot.State.Phase != Phase.Publishing ||
            publication != new Publication(42, "team", revised) ||
            report.Handle(new Delivered(42)).State.Phase != Phase.Published ||
            report.Handle(new Delivered(42)).Accepted || original.Lines.Count != 1 || report.TryRead(out _))
            throw new Exception("Report mismatch");
        Console.WriteLine("Report: B with 2 lines confirmed once. Wrong id, duplicate and in-flight edit refused.");
    }
}
