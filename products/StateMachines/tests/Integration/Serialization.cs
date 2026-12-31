using System.Text.Json.Serialization;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Operations;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<Operations.Edit.Order, Operations.Edit.Change, Operations.Edit.SaveOrder>;

internal static class Serialization
{
    private static readonly Edit.Order Initial = new(4, 50, new(5, new(2, 10), new(1, 5)));
    private static readonly Assumptions Bounds = new(TimeSpan.FromHours(1), null, false);

    public static void Test()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            NestedOrder(Path.Combine(directory.FullName, "order"));
            RejectLoss(Path.Combine(directory.FullName, "loss"));
        }
        finally { directory.Delete(recursive: true); }
        Console.WriteLine("Nested order recovered, existing files preserved and lossy JSON rejected before dispatch.");
    }

    private static void NestedOrder(string path)
    {
        const string resource = "注文/42";
        var operation = new Operation<Edit.Order, Edit.Change, Edit.SaveOrder>(
            new(Initial, Edit.Decide), "edit/1", Bounds, Guarantee.SameOutcome);
        var change = new Edit.Change(4, 1, 5);
        var updated = new Edit.Order(5, 50, new(5, new(2, 10), new(5, 5)));
        var receiver = new Receiver();
        using (var journal = Journal.CreateFile(path, resource, Initial))
        {
            var receipt = operation.Bind(journal, receiver).Execute("A", 0, change);
            Check(receipt.Status == ExecutionStatus.Uncertain, "Expected lost reply");
        }

        byte[] original = File.ReadAllBytes(path);
        Throws<IOException>(() => Journal.CreateFile(path, resource, Initial).Dispose());
        Throws<InvalidDataException>(() => Journal.OpenFile(path, resource, updated).Dispose());
        Check(original.SequenceEqual(File.ReadAllBytes(path)), "Failed open changed the log");

        using (var journal = Journal.OpenFile(path, resource, Initial))
        {
            Check(journal.Pending is { } entry && entry.Input == change && entry.Before == Initial &&
                entry.After == updated && entry.Effect == new Edit.SaveOrder(4, updated), "Lost nested plan");
            var receipt = operation.Bind(journal, receiver).Resume("A");
            Check(receipt.Status == ExecutionStatus.Completed && receipt.State == updated, "Failed to resume");
        }
        using var replay = Journal.OpenFile(path, resource, Initial);
        Check(replay.Current == new ResourceSnapshot<Edit.Order>(1, updated, null), "Lost order on reopen");
        Check(operation.Bind(replay, receiver).Execute("A", 0, change).State == updated &&
            receiver.Calls == 2, "Duplicate request dispatched");
    }

    private readonly record struct Lossy([property: JsonIgnore] int Quantity);

    private static void RejectLoss(string path)
    {
        Throws<InvalidDataException>(() =>
            OperationJournal<Lossy, int, int>.CreateFile(path, "order", new(5)).Dispose());
        Check(!File.Exists(path), "Lossy initial state created a file");

        var operation = new Operation<Edit.Order, Lossy, Edit.SaveOrder>(
            new(Initial, (s, i) => Edit.Decide(s, new(4, 1, i.Quantity))), "edit/1", Bounds, Guarantee.SameOutcome);
        var receiver = new Receiver();
        using (var journal = OperationJournal<Edit.Order, Lossy, Edit.SaveOrder>.CreateFile(path, "order", Initial))
        {
            var host = operation.Bind(journal, receiver);
            Throws<InvalidDataException>(() => host.Execute("A", 0, new(5)));
            Check(receiver.Calls == 0, "Lossy input reached the receiver");
            Throws<InvalidOperationException>(() => _ = host.Current);
        }
        using var replay = OperationJournal<Edit.Order, Lossy, Edit.SaveOrder>.OpenFile(path, "order", Initial);
        Check(replay.Current == new ResourceSnapshot<Edit.Order>(0, Initial, null), "Lossy intent persisted");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private sealed class Receiver : IReceiver<Edit.SaveOrder>
    {
        public int Calls;
        public ReceiverContract Contract => new(ReplaySafety.Idempotent);
        public EffectOutcome Apply(RequestKey key, Edit.SaveOrder effect, CancellationToken token) =>
            ++Calls == 1 ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, Edit.SaveOrder effect, CancellationToken token) =>
            new(Apply(key, effect, token));
    }
}
