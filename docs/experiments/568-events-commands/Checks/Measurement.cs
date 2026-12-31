using System.Diagnostics;
using System.Threading.Channels;

namespace Trial;

// Same immutable two-command batches, checked arithmetic, one gate, FIFO, no consumer I/O.
// The handwritten rule is fixed and cannot re-enter. Actor and queue creation stay outside timing.
internal static class Measurement
{
    private sealed class Handwritten
    {
        private readonly Lock gate = new();
        private readonly Channel<Batch<int>> channel = Channel.CreateUnbounded<Batch<int>>(
            new UnboundedChannelOptions { SingleWriter = true, AllowSynchronousContinuations = false });
        private int balance;
        private long version;

        public Receipt<int> Handle(int amount)
        {
            lock (gate)
            {
                int after = checked(balance + amount);
                if (after < 0) return new(version, balance, "insufficient");
                long v = checked(version + 1);
                if (amount > 0 && !channel.Writer.TryWrite(new(v, [amount, after]))) throw new InvalidOperationException();
                (version, balance) = (v, after);
                return new(v, after, null);
            }
        }
        public bool TryRead(out Batch<int> batch) => channel.Reader.TryRead(out batch);
    }

    private static readonly Machine<int,int,int> Counter = new(0, (balance, amount) =>
    {
        int after = checked(balance + amount);
        if (after < 0) return Transition<int,int>.Reject("insufficient");
        return amount > 0 ? new(after, amount, after) : new(after);
    });
    private delegate bool Take(out Batch<int> batch);
    private static readonly int[] amounts = [0, 1, -1, -2];

    internal static void Run()
    {
        var hand = new Handwritten();
        var instance = Counter.CreateInstance();
        var random = new Random(568);
        for (int i = 0; i < 4000; i++)
        {
            int amount = i < amounts.Length ? amounts[i] : random.Next(-10, 11);
            if (instance.Handle(amount) != hand.Handle(amount)) throw new Exception("Receipt mismatch");
            bool got = instance.TryRead(out var a);
            if (hand.TryRead(out var b) != got || got && (a.Version != b.Version ||
                !a.Commands.SequenceEqual(b.Commands))) throw new Exception("Batch mismatch");
        }
        Console.WriteLine("Cost: 4000 mixed events matched the handwritten receipts, versions and commands.");
        hand = new Handwritten();
        instance = Counter.CreateInstance();
        Measure("hand", hand.Handle, hand.TryRead);
        Measure("machine", instance.Handle, instance.TryRead);
    }

    private static void Measure(string name, Func<int,Receipt<int>> post, Take take)
    {
        const int rounds = 12_500, count = rounds * 4;
        var times = new double[51];
        var bytes = new long[51];
        long version = 0;
        for (int trial = -6; trial < times.Length; trial++)
        {
            int accepted = 0, received = 0, total = 0;
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (int i = 0; i < rounds; i++)
                foreach (int amount in amounts)
                {
                    var result = post(amount);
                    if (result.Accepted) accepted++;
                    if (take(out var batch))
                    {
                        received++;
                        total += batch.Commands[1];
                        if (batch.Version != result.Version) throw new Exception("Wrong version");
                    }
                    version = result.Version;
                }
            double elapsed = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
            long difference = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (accepted != rounds * 3 || received != rounds || total != rounds ||
                version != (trial + 7L) * rounds * 3) throw new Exception("Bad workload");
            if (trial < 0) continue;
            times[trial] = elapsed / count;
            bytes[trial] = difference;
        }
        Array.Sort(times);
        Array.Sort(bytes);
        Console.WriteLine(FormattableString.Invariant(
            $"{name}: p50 {times[25]:F1}, p95 {times[48]:F1} ns/event; {bytes[25]/(double)count:F2} B/event, {1e3/times[25]:F2} M events/s"));
    }
}
