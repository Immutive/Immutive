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
        var release = new Reset();
        if (!instance.Handle(release).Accepted) throw new Exception("First reset unavailable");
        instance.Handle(new Emergency());
        if (instance.Handle(release).Accepted) failures.Add("old reset cleared second emergency");
        if (failures.Count > 0) throw new Exception(string.Join(", ", failures));
    }
}
