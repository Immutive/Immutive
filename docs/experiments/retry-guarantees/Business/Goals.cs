namespace Retry;

public readonly record struct Print(int Labels);
public readonly record struct Batch(int Total);
public readonly record struct Snapshot(int Total);

public static class Goals
{
    public static Print Send(Print s) => new(s.Labels + 1);
    public static bool Safe(Print s) => s.Labels <= 1;
    public static bool Complete(Print s) => s.Labels == 1;
    public static bool AtLeastOne(Print s) => s.Labels >= 1;

    public static Batch Import(Batch s) => new(s.Total + 7);
    public static bool Safe(Batch s) => s.Total <= 7;
    public static bool Complete(Batch s) => s.Total == 7;

    public static Snapshot Replace(Snapshot s) => new(7);
    public static bool Safe(Snapshot s) => s.Total <= 7;
    public static bool Complete(Snapshot s) => s.Total == 7;
}
