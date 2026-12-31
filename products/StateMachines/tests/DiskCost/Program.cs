using System.Diagnostics;
using System.Globalization;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<int, int, int>;

// Pass an existing directory on the target volume. Files are unique to this process.
string folder = args.Length == 0 ? Path.GetTempPath() : args.Single();
const int count = 128;
var ids = Enumerable.Range(0, count).Select(i => i.ToString("D4", CultureInfo.InvariantCulture)).ToArray();
var operation = new Operation<int, int, int>(
    new(0, (s, i) => Decision.Accept(s + i, i), s => s >= 0),
    "counter/v1", new(TimeSpan.Zero, TimeSpan.Zero, false), Guarantee.AtMostOnce);

Sample Measure()
{
    const string resource = "counter";
    var receiver = new Receiver();
    string path = Path.Combine(folder, $"disk-cost-{Guid.NewGuid():N}.log");
    var start = Start();
    var created = Journal.CreateFile(path, resource, 0);
    var creation = Stop(start);
    try
    {
        (double Us, long Bytes) writes;
        using (created)
        {
            var runner = operation.Bind(created, receiver);
            start = Start();
            for (int i = 0; i < count; i++)
            {
                var result = runner.Execute(ids[i], i, 1);
                if (result.Status != ExecutionStatus.Completed || result.State != i + 1)
                    throw new InvalidOperationException("Unexpected confirmation.");
            }
            writes = Stop(start);
        }

        long size = new FileInfo(path).Length;
        start = Start();
        using var loaded = Journal.OpenFile(path, resource, 0);
        var opening = Stop(start);
        var reopened = operation.Bind(loaded, receiver);
        var expected = new ResourceSnapshot<int>(count, count, null);
        if (reopened.Current != expected || receiver.Calls != count)
            throw new InvalidOperationException("Wrong restored version, state or effect count.");
        for (int i = count - 1; i >= 0; i--)
        {
            var receipt = reopened.Resume(ids[i]);
            if (receipt.Status != ExecutionStatus.Completed || receipt.State != i + 1)
                throw new InvalidOperationException("Wrong historical result.");
        }
        if (receiver.Calls != count || reopened.Current != expected)
            throw new InvalidOperationException("History triggered a resend or changed the current state.");
        return new(creation.Us, writes.Us / count, opening.Us, size,
            creation.Bytes, writes.Bytes, opening.Bytes);
    }
    finally { File.Delete(path); }
}

static (long Bytes, long Ticks) Start() =>
    (GC.GetAllocatedBytesForCurrentThread(), Stopwatch.GetTimestamp());

static (double Us, long Bytes) Stop((long Bytes, long Ticks) start) =>
    (Stopwatch.GetElapsedTime(start.Ticks).TotalMicroseconds, GC.GetAllocatedBytesForCurrentThread() - start.Bytes);

_ = Measure(); // Warm serializer and JIT, then use a new file for each of the five trials.
var runs = Enumerable.Range(0, 5).Select(_ => Measure()).ToArray();
T Median<T>(Func<Sample, T> field) => runs.Select(field).Order().ElementAt(runs.Length / 2);

Console.WriteLine("trial,requests,create_us,execute_us_per_request,open_us,file_bytes,create_alloc_bytes,execute_batch_alloc_bytes,open_alloc_bytes");
for (int i = 0; i < runs.Length; i++) runs[i].Print((i + 1).ToString(CultureInfo.InvariantCulture), count);
new Sample(Median(r => r.Create), Median(r => r.Execute), Median(r => r.Open), Median(r => r.Size),
    Median(r => r.CreateBytes), Median(r => r.BatchBytes), Median(r => r.OpenBytes)).Print("median", count);

readonly record struct Sample(double Create, double Execute, double Open, long Size,
    long CreateBytes, long BatchBytes, long OpenBytes)
{
    public void Print(string trial, int requests) => Console.WriteLine(FormattableString.Invariant(
        $"{trial},{requests},{Create:F2},{Execute:F2},{Open:F2},{Size},{CreateBytes},{BatchBytes},{OpenBytes}"));
}

sealed class Receiver : IReceiver<int>
{
    public int Calls { get; private set; }
    public ReceiverContract Contract => new(ReplaySafety.None);
    public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
    {
        Calls++;
        return EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) =>
        throw new NotSupportedException();
}
