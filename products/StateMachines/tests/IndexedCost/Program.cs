using System.Diagnostics;
using System.Runtime.CompilerServices;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;

internal static class Program
{
    private static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? message = null)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Main(string[] args)
    {
        if (args.Length > 2 || args.Length > 0 && args[0] != "--measure")
            throw new ArgumentException("Usage: IndexedCost [--measure [existing-directory]]");
        string dir = Path.Combine(args.Length == 2 ? Path.GetFullPath(args[1]) : Path.GetTempPath(),
            $"indexed-cost-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            foreach (bool hand in new[] { true, false })
            {
                foreach (string phase in new[] { "before-intent", "head-changed", "witness-changed",
                    "intent-ready", "intent-committed", "receipt-staged", "final-ready", "final-committed" })
                    Interrupt(dir, hand, phase);
                foreach (var mode in Enum.GetValues<Case>()) CheckRecovery(dir, hand, mode);
            }
            if (args.Length == 0)
                Console.WriteLine("Counter parity passed for 8 write interruptions, confirmation, lost reply, review and stale IDs.");
            else Measure(dir);
        }
        finally
        {
            IndexedFaults.OnPhase = null;
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void Interrupt(string dir, bool hand, string at)
    {
        string path = Path.Combine(dir, $"{hand}-{at}");
        var port = new Receiver(Case.Confirm);
        Counter Start(bool create) => Counter.Start(hand, path, path + ".anchor", port, create);
        using (var app = Start(true))
        {
            IndexedFaults.OnPhase = phase => { if (phase == at) throw new IOException(at); };
            try
            {
                app.Execute("A", 0, 1);
                throw new InvalidOperationException($"Phase {at} was never reached");
            }
            catch (IOException error) when (error.Message == at) { }
            finally { IndexedFaults.OnPhase = null; }
        }

        using var opened = Start(false);
        bool sent = at is "receipt-staged" or "final-ready" or "final-committed";
        bool completed = at == "final-committed";
        bool pending = !completed && (sent || at == "intent-committed");
        Require(port.Attempts == (sent ? 1 : 0) && port.Effects == port.Attempts);
        Require(opened.Current == new ResourceSnapshot<int>(completed ? 1 : 0, completed ? 1 : 0, pending ? "A" : null));
        Require(opened.Pending?.Status == (pending ? Uncertain : null));
        if (!completed && !pending) Require(opened.Resume("A").Status == NotFound);
        if (pending) Require(opened.Execute("B", 0, 1).Status == Busy);
        var result = completed || pending ? opened.Resume("A") : opened.Execute("A", 0, 1);
        Require(result.Status == Completed && result.State == 1);
        Require(opened.Current == new ResourceSnapshot<int>(1, 1, null));
        Require(port.Effects == 1 && port.Attempts == (pending && sent ? 2 : 1));
    }

    private static void CheckRecovery(string dir, bool hand, Case mode)
    {
        string path = Path.Combine(dir, $"{hand}-{mode}");
        var port = new Receiver(mode);
        Counter Start(bool create) => Counter.Start(hand, path, path + ".anchor", port, create);
        var writes = new Writes();
        IndexedFaults.OnPhase = writes.Count;
        using (var app = Start(true))
        {
            Require(app.Execute("bad", 0, -1).Status == Rejected);
            Require(app.Execute("A", 1, 1).Status == Conflict);
            Require(app.Execute("A", 0, 1).Status == (mode == Case.Confirm ? Completed : Uncertain));
        }
        using (var app = Start(false))
        {
            Require(app.Execute("A", 0, -1).Status == Conflict);
            if (mode != Case.Confirm) Require(app.Execute("B", 0, 1).Status == Busy);
            Require(app.Resume("A").Status == (mode == Case.Review ? NeedsReview : Completed));
        }
        using var final = Start(false);
        if (mode == Case.Review)
        {
            Require(final.Resume("A").Status == NeedsReview && final.Execute("B", 0, 1).Status == Busy);
            Require(final.Current == new ResourceSnapshot<int>(0, 0, "A") && final.Pending?.Status == NeedsReview);
        }
        else
        {
            var result = final.Execute("B", 1, -1);
            if (mode == Case.Lost)
            {
                Require(result.Status == Uncertain);
                result = final.Resume("B");
            }
            Require(result.Status == Completed && result.State == 0);
            Require(final.Resume("A").State == 1 && final.Execute("A", 0, 1).State == 1);
            Require(final.Current == new ResourceSnapshot<int>(2, 0, null));
            Require(final.Execute("C", 0, 1).Status == Conflict); // Same value, later source version.
        }
        int count = mode == Case.Review ? 1 : 2;
        Require(port.Effects == count && port.Attempts == (mode == Case.Lost ? 2 : 1) * count);
        writes.Check(count, mode);
        IndexedFaults.OnPhase = null;
    }

    private sealed class Writes
    {
        internal int Head, Witness, Commits, Receipts;

        internal void Count(string phase)
        {
            switch (phase)
            {
                case "head-changed": Head++; break;
                case "witness-changed": Witness++; break;
                case "intent-committed": case "review-committed": case "final-committed": Commits++; break;
                case "receipt-staged": Receipts++; break;
            }
        }

        internal void Check(int count, Case mode)
        {
            Require(Head == 2 * count && Witness == Head && Commits == Head);
            Require(Receipts == (mode == Case.Review ? 0 : count));
        }
    }

    private static readonly string[] Ids = Enumerable.Range(0, 16).Select(i => i.ToString("D4")).ToArray();

    private static void Measure(string dir)
    {
        Console.WriteLine("case,pair,position,runner,jobs,attempts,effects,commits,head_cas,witness_cas,receipts,db_B,witness_B,execute_us_per_job,execute_B_per_job,reopen_us,reopen_B,lookup_us_per_job,lookup_B_per_job");
        foreach (var mode in Enum.GetValues<Case>())
        for (int trial = 0; trial <= 8; trial++)
        for (int pos = 0; pos < 2; pos++)
        {
            bool hand = (trial + pos) % 2 == 0;
            string path = Path.Combine(dir, $"sample-{mode}-{trial}-{pos}");
            string witness = path + ".anchor";
            var port = new Receiver(mode);
            int count = mode == Case.Review ? 1 : Ids.Length;
            var writes = new Writes();
            var expected = mode == Case.Review ? NeedsReview : Completed;
            (double Us, long Bytes) batch;
            using (var app = Counter.Start(hand, path, witness, port, true))
            {
                IndexedFaults.OnPhase = writes.Count;
                var begin = Start();
                for (int i = 0; i < count; i++)
                {
                    var result = app.Execute(Ids[i], i, 1);
                    if (result.Status == Uncertain) result = app.Resume(Ids[i]);
                    Require(result.Status == expected);
                }
                batch = Stop(begin);
            }
            var reopen = Start();
            using var restored = Counter.Start(hand, path, witness, port, false);
            var opening = Stop(reopen);
            var lookup = Start();
            for (int i = count - 1; i >= 0; i--)
            {
                var result = restored.Resume(Ids[i]);
                Require(result.Status == expected && result.State == (mode == Case.Review ? 0 : i + 1));
            }
            var query = Stop(lookup);
            int closed = mode == Case.Review ? 0 : count;
            Require(restored.Current == new ResourceSnapshot<int>(closed, closed, closed == 0 ? Ids[0] : null));
            Require(port.Effects == count && port.Attempts == (mode == Case.Lost ? 2 : 1) * count);
            writes.Check(count, mode);
            IndexedFaults.OnPhase = null;
            if (trial == 0) continue;
            Console.WriteLine(FormattableString.Invariant(
                $"{mode},{trial},{pos + 1},{(hand ? "hand" : "api")},{count},{port.Attempts},{port.Effects},{writes.Commits},{writes.Head},{writes.Witness},{writes.Receipts},{new FileInfo(path).Length},{new FileInfo(witness).Length},{batch.Us / count:F3},{(double)batch.Bytes / count:F1},{opening.Us:F3},{opening.Bytes},{query.Us / count:F3},{(double)query.Bytes / count:F1}"));
        }
    }

    private static (long Bytes, long Time) Start() => (GC.GetAllocatedBytesForCurrentThread(), Stopwatch.GetTimestamp());
    private static (double Us, long Bytes) Stop((long Bytes, long Time) start) =>
        (Stopwatch.GetElapsedTime(start.Time).TotalMicroseconds, GC.GetAllocatedBytesForCurrentThread() - start.Bytes);
}
