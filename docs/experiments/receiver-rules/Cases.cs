using Retry;

internal sealed record Goal<T>(string Name, T Initial, Func<T,T> Apply, Func<T,bool> Safe,
    Func<T,bool> Complete, bool CountExecutions = false) where T : struct;

internal static class Cases
{
    public static readonly Goal<Print> Print = new("Print", new(0), Goals.Send, Goals.Safe, Goals.Complete);
    public static readonly Goal<Batch> Import = new("Import", new(0), Goals.Import, Goals.Safe, Goals.Complete);
    public static readonly Goal<Snapshot> Replace = new("Replace", new(0), Goals.Replace, Goals.Safe, Goals.Complete);
    public static readonly Goal<Snapshot> ReplaceOnce = Replace with { Name = "ReplaceOnce", CountExecutions = true };
}
