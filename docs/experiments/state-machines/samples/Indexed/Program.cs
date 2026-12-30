using Immutive.StateMachines;
using Operations;
using Journal = Immutive.StateMachines.OperationJournal<Operations.Edit.Order, Operations.Edit.Change, Operations.Edit.SaveOrder>;

var initial = new Edit.Order(4, 50, new(5, new(2, 10), new(1, 5)));
var edit = new Operation<Edit.Order, Edit.Change, Edit.SaveOrder>(
    new(initial, Edit.Decide), "edit/v1",
    new Assumptions(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);
var receiver = new OrderService(initial);
var demo = Directory.CreateTempSubdirectory();
var data = Path.Join(demo.FullName, "orders.db");
var witness = Path.Join(demo.FullName, "protected.db");
try
{
    using (var journal = Journal.CreateIndexed(data, witness, "order-7", initial))
    {
        var app = edit.Bind(journal, receiver);
        var a = app.Execute("A", 0, new(4, 0, 3));
        Console.WriteLine($"A {a.Status} revision={a.State.Revision}");
    }

    // Copy only a closed database. A real service protects the witness independently.
    var old = Path.Join(demo.FullName, "old.db");
    File.Copy(data, old);
    using (var journal = Journal.OpenIndexed(data, witness, "order-7", initial))
    {
        var app = edit.Bind(journal, receiver);
        var b = await app.ExecuteAsync("B", 1, new(5, 0, 2));
        Console.WriteLine($"B {b.Status} revision={b.State.Revision}");
    }

    using (var journal = Journal.OpenIndexed(data, witness, "order-7", initial))
    {
        var app = edit.Bind(journal, receiver);
        var historical = app.Resume("A");
        var current = app.Current;
        Console.WriteLine($"A receipt={historical.State.Revision} current={current.State.Revision} writes={receiver.Writes}");
        if (current.Version != 2 || current.State.Group != initial.Group || current.State.Revision != 6 ||
            app.Execute("C", 0, new(4, 0, 1)).Status != ExecutionStatus.Conflict || receiver.Writes != 2)
            throw new InvalidOperationException("Stale update");
    }

    try
    {
        using var stale = Journal.OpenIndexed(old, witness, "order-7", initial);
        throw new InvalidOperationException("Accepted an old snapshot");
    }
    catch (InvalidDataException) { Console.WriteLine("Stale snapshot refused"); }
}
finally { demo.Delete(recursive: true); } // Only the demo discards its files.

sealed class OrderService(Edit.Order order) : IReceiver<Edit.SaveOrder>
{
    public int Writes { get; private set; }
    public ReceiverContract Contract => new(ReplaySafety.None);
    public EffectOutcome Apply(RequestKey key, Edit.SaveOrder save, CancellationToken token)
    {
        if (order.Revision != save.ExpectedRevision) throw new InvalidOperationException("Wrong revision");
        order = save.Value;
        Writes++;
        return EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, Edit.SaveOrder save, CancellationToken token) =>
        new(Apply(key, save, token));
}
