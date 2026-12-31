namespace Trial;

internal static class Boundary
{
    public static void Run()
    {
        var failures = new List<string>();
        if (default(Step<int,int>).Accepted) failures.Add("default step was accepted");
        if (default(Receipt<int>).Accepted) failures.Add("default receipt was accepted");

        var instance = DriveControl.Machine.CreateInstance();
        instance.Handle(new Emergency());
        var release = new Reset(1);
        if (!instance.Handle(release).Accepted) throw new Exception("First reset unavailable");
        instance.Handle(new Emergency());
        if (instance.Handle(release).Accepted) failures.Add("old reset cleared second emergency");
        if (!instance.Handle(new Reset(2)).Accepted || instance.Handle(new StartRequested(1, 1)).Accepted)
            failures.Add("old start authorized after reset");
        if (!instance.Handle(new StartRequested(1, 2)).Accepted) failures.Add("fresh start rejected");
        var terminal = new Drive(Mode.Latched, 1, long.MaxValue);
        if (DriveControl.Machine.Step(terminal, new Emergency()).Accepted ||
            DriveControl.Machine.Step(terminal, new Reset(long.MaxValue)).Accepted)
            failures.Add("exhausted trip number reused");
        if (failures.Count > 0) throw new Exception(string.Join(", ", failures));
    }
}
