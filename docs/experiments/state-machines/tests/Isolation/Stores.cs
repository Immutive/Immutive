using Immutive.StateMachines;
using Group = Immutive.StateMachines.IndependentGroup<int, int, int>;
using Journal = Immutive.StateMachines.OperationJournal<int, int, int>;
using Runner = Immutive.StateMachines.BoundOperation<int, int, int>;

internal enum Mode { Batch, Split, Isolated }

internal sealed class Stores : IDisposable
{
    private readonly List<IDisposable> owned = [];
    private readonly Group? group;
    private readonly Submission<int>[][] chunks = [];
    internal Runner[] Targets { get; }

    internal Stores(string directory, int count, Mode mode, Device device, bool reopen = false)
    {
        Targets = new Runner[count];
        try
        {
            if (mode == Mode.Isolated)
            {
                for (int i = 0; i < count; i++)
                {
                    string path = Path.Join(directory, $"{i}.db");
                    var journal = reopen ? Journal.OpenIndexed(path, path + ".proof", i.ToString(), 0)
                                         : Journal.CreateIndexed(path, path + ".proof", i.ToString(), 0);
                    owned.Add(journal);
                    Targets[i] = Consumer.Add.Bind(journal, device);
                }
                return;
            }
            var initial = Enumerable.Range(0, count).ToDictionary(i => i.ToString(), _ => 0);
            string db = Path.Join(directory, "all.db");
            group = reopen ? Group.Open(db, db + ".proof", initial, Consumer.Add, device)
                           : Group.Create(db, db + ".proof", initial, Consumer.Add, device);
            owned.Add(group);
            for (int i = 0; i < count; i++) Targets[i] = group.For(i.ToString());
            chunks = Enumerable.Range(0, count).Select(i => new Submission<int>(i.ToString(), "A", 0, 1))
                .Chunk(mode == Mode.Batch ? count : Math.Max(1, count / 2)).ToArray();
        }
        catch { Dispose(); throw; }
    }

    internal Task Dispatch(Action<int, Execution<int>?> observe, Action<int>? starting = null)
    {
        if (group == null) return Consumer.Dispatch(Targets, observe, starting: starting);
        int first = 0;
        foreach (var chunk in chunks)
        {
            starting?.Invoke(first);
            try
            {
                var results = group.Execute(chunk);
                for (int j = 0; j < results.Length; j++) observe(first + j, results[j]);
            }
            catch (LostReply)
            {
                // Earlier confirmations in this chunk may already be durable.
                for (int j = 0; j < chunk.Length; j++) observe(first + j, null);
            }
            first += chunk.Length;
        }
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        foreach (var resource in owned) resource.Dispose();
    }
}
