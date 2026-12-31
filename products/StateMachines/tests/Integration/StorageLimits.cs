using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<int, int, int>;

internal static class StorageLimits
{
    internal static void Check()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            CheckStore(Path.Combine(folder.FullName, "file"), indexed: false);
            if (OperatingSystem.IsLinux()) CheckStore(Path.Combine(folder.FullName, "indexed"), indexed: true);
        }
        finally { folder.Delete(recursive: true); }
    }

    private static void CheckStore(string path, bool indexed)
    {
        Journal Open(bool create) => (indexed, create) switch
        {
            (true, true) => Journal.CreateIndexed(path, path + ".witness", "unit", 0),
            (true, false) => Journal.OpenIndexed(path, path + ".witness", "unit", 0),
            (false, true) => Journal.CreateFile(path, "unit", 0),
            _ => Journal.OpenFile(path, "unit", 0)
        };

        var operation = new Operation<int, int, int>(new(0, (n, i) =>
            Decision.Accept(n + i, i)), "counter/1");
        var receiver = new Receiver();
        string tooLarge = new('A', 8 * 1024 * 1024);
        using (var journal = Open(true))
        {
            var app = operation.Bind(journal, receiver);
            try
            {
                app.Execute(tooLarge, 0, 1);
                app.Resume(tooLarge);
                app.Resolve(new(new("unit", tooLarge), 0, Resolution.Applied, "r"));
                throw new InvalidOperationException("The final frame should exceed the storage limit.");
            }
            catch (InvalidDataException)
            {
                if (receiver.Calls != 0)
                    throw new InvalidOperationException("Dispatched before reserving space for evidence.");
            }
        }

        using var fresh = Open(false);
        if (fresh.Pending != null || fresh.Current.Version != 0)
            throw new InvalidOperationException("Oversized intent persisted.");

        // A large ID with room for the evidence must still work on the same store.
        string fits = new('B', 8 * 1024 * 1024 - 2048);
        var runner = operation.Bind(fresh, receiver);
        if (runner.Execute(fits, 0, 1).Status != ExecutionStatus.Uncertain ||
            runner.Resume(fits).Status != ExecutionStatus.NeedsReview ||
            runner.Resolve(new(new("unit", fits), 0, Resolution.Applied, new string('r', 1024))).Status
                != ExecutionStatus.Completed || receiver.Calls != 1 || runner.Current.Version != 1)
            throw new InvalidOperationException("Expected one resolved request.");
    }

    private sealed class Receiver : IReceiver<int>
    {
        internal int Calls;
        public ReceiverContract Contract => default;
        public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
        {
            Calls++;
            return EffectOutcome.Unknown;
        }
    }
}
