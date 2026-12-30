using Immutive.StateMachines;
using static Immutive.StateMachines.ExecutionStatus;
using static Trial.ReportCommand;
using Journal = Immutive.StateMachines.OperationJournal<Trial.Document, Trial.ReportCommand, Trial.Intent<Trial.PublishReport>>;

namespace Trial;

internal static class Interleavings
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static readonly ResourceSnapshot<Document> Pending = new(2, new(Phase.Approved, Copy.B), "publish");
    private static readonly ResourceSnapshot<Document> Published = new(3, new(Phase.Published, Copy.B), null);

    private enum Reply { ConfirmAfterCancel, Cancel, Disconnect }

    internal static async Task Run()
    {
        foreach (bool useAsync in new[] { false, true })
        {
            foreach (var reply in Enum.GetValues<Reply>())
                await Stalled(useAsync, reply);

            // At most two ticks in transit. A key applied at tick zero expires at tick ten.
            await Lost(useAsync, 9, 7, Completed, dropRequest: true);
            await Lost(useAsync, 9, 7, Completed);
            await Lost(useAsync, 9, 8, NeedsReview);
            await Lost(useAsync, 6, 6, Completed);
            await Lost(useAsync, 6, 7, NeedsReview);
        }
        Console.WriteLine("Sync and async passed 16 schedules covering late replies, contention, loss and retry limits.");
    }

    private static async Task Stalled(bool useAsync, Reply reply)
    {
        using var cancellation = new CancellationTokenSource();
        var applied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ack = new TaskCompletionSource<EffectOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        int writes = 0, otherWrites = 0;
        Task<EffectOutcome> Send(RequestKey key, PublishReport report, CancellationToken token)
        {
            if (key == new RequestKey("other", "publish"))
            {
                Check(report.Copy == Copy.A, "crossed resource payload");
                otherWrites++;
                return Task.FromResult(EffectOutcome.Confirmed);
            }
            Check(key == new RequestKey("main", "publish") && report.Copy == Copy.B &&
                token == cancellation.Token, "wrong request, copy or cancellation token");
            writes++;
            applied.SetResult();
            return ack.Task.WaitAsync(Timeout);
        }

        var receiver = new Receiver(useAsync, Send);
        using var journal = new Journal("main", Samples.Reports.Initial);
        using var independent = new Journal("other", Samples.Reports.Initial);
        var runner = Samples.Reports.Bind("report/v1", journal, receiver);
        var peer = Samples.Reports.Bind("report/v1", journal, receiver);
        var other = Samples.Reports.Bind("report/v1", independent, receiver);
        Check(runner.Execute("early", 0, Publish).Status == Rejected &&
            runner.Execute("edit", 0, EditB).Status == Completed &&
            runner.Execute("approve", 1, Approve).Status == Completed && writes == 0, "local work sent");

        var attempt = useAsync
            ? runner.ExecuteAsync("publish", 2, Publish, cancellation.Token).AsTask()
            : Task.Run(() => runner.Execute("publish", 2, Publish, cancellation.Token));
        try
        {
            await Task.WhenAny(applied.Task, attempt).WaitAsync(Timeout);
            Check(!attempt.IsCompleted && runner.Current == Pending && writes == 1 &&
                journal.Pending?.Effect.Value == new PublishReport(Copy.B), "expected a pending publication of B");
            Check(peer.Execute("race", 2, EditA).Status == Busy &&
                peer.Execute("publish", 2, Publish).Status == Busy &&
                (await peer.ResumeAsync("publish")).Status == Busy, "shared journal admitted a contender");
            Check(other.Execute("approve", 0, Approve).Status == Completed && otherWrites == 0, "other approval");
            var second = useAsync ? await other.ExecuteAsync("publish", 1, Publish) : other.Execute("publish", 1, Publish);
            Check(second.Status == Completed && second.State == new Document(Phase.Published, Copy.A) &&
                otherWrites == 1 && peer.Current == Pending, "unrelated resource blocked or changed main");

            if (reply != Reply.Disconnect) cancellation.Cancel();
            Check(!attempt.IsCompleted && peer.Current == Pending, "abandoned outstanding reply");
        }
        catch
        {
            // Release the writer before the journal is disposed, even if an assertion fails.
            ack.TrySetResult(EffectOutcome.Unknown);
            await attempt.WaitAsync(Timeout);
            throw;
        }

        if (reply == Reply.ConfirmAfterCancel)
        {
            ack.SetResult(EffectOutcome.Confirmed);
            var result = await attempt.WaitAsync(Timeout);
            Check(result.Status == Completed && result.State == Published.State && peer.Current == Published,
                "cancellation hid confirmation");
            Check(peer.Execute("race", 2, EditA).Status == Conflict &&
                peer.Execute("publish", 2, Publish).Status == Completed && peer.Current == Published,
                "stale version or duplicate changed outcome");
        }
        else
        {
            if (reply == Reply.Cancel) ack.SetCanceled(cancellation.Token);
            else ack.SetException(new IOException("lost acknowledgement"));
            try { await attempt.WaitAsync(Timeout); throw new InvalidOperationException("missing receiver failure"); }
            catch (OperationCanceledException) when (reply == Reply.Cancel) { }
            catch (IOException) when (reply == Reply.Disconnect) { }
            Check(peer.Current == Pending && journal.Pending?.Status == Uncertain &&
                peer.Execute("race", 2, EditA).Status == Busy, "lost intent after application");
            var review = useAsync ? await peer.ResumeAsync("publish") : peer.Resume("publish");
            Check(review.Status == NeedsReview && review.State == Pending.State &&
                runner.Current == Pending && journal.Pending?.Status == NeedsReview, "unsafe recovery");
        }
        Check(writes == 1 && otherWrites == 1, "duplicate physical publication");
    }

    private static async Task Lost(bool useAsync, int window, int elapsed, ExecutionStatus expected, bool dropRequest = false)
    {
        var clock = new Clock();
        int attempts = 0, writes = 0;
        long expires = 0;
        Task<EffectOutcome> Send(RequestKey key, PublishReport report, CancellationToken token)
        {
            Check(key == new RequestKey("main", "publish") && report.Copy == Copy.B, "replay changed key or copy");
            attempts++;
            if (attempts == 1 && dropRequest) return Task.FromResult(EffectOutcome.Unknown);
            if (attempts > 1) clock.Ticks += 2;
            if (clock.Ticks >= expires)
            {
                writes++;
                expires = clock.Ticks + 10;
            }
            return Task.FromResult(attempts == 1 ? EffectOutcome.Unknown : EffectOutcome.Confirmed);
        }

        var receiver = new Receiver(useAsync, Send, new(ReplaySafety.Deduplicated, TimeSpan.FromTicks(10)));
        var bounds = new Assumptions(TimeSpan.FromTicks(window), TimeSpan.FromTicks(2), false);
        using var journal = new Journal("main", Samples.Reports.Initial);
        var runner = Samples.Reports.Bind("report/v1", journal, receiver, bounds, Guarantee.AtMostOnce, clock);
        Check((await runner.ExecuteAsync("edit", 0, EditB)).Status == Completed &&
            (await runner.ExecuteAsync("approve", 1, Approve)).Status == Completed && attempts == 0, "local dispatch");
        var result = useAsync ? await runner.ExecuteAsync("publish", 2, Publish) : runner.Execute("publish", 2, Publish);
        Check(result.Status == Uncertain && result.State == Pending.State && runner.Current == Pending &&
            attempts == 1 && writes == (dropRequest ? 0 : 1), "lost request and reply must look alike locally");
        clock.Ticks = elapsed;
        var resumed = useAsync ? await runner.ResumeAsync("publish") : runner.Resume("publish");
        var snapshot = expected == Completed ? Published : Pending;
        Check(resumed.Status == expected && resumed.State == snapshot.State && runner.Current == snapshot &&
            attempts == (expected == Completed ? 2 : 1) && writes == 1, $"retry window {window}, elapsed {elapsed}");
    }

    private sealed class Clock : TimeProvider
    {
        public long Ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(Ticks);
    }

    private sealed class Receiver(bool useAsync, Func<RequestKey, PublishReport, CancellationToken, Task<EffectOutcome>> send,
        ReceiverContract contract = default) : IReceiver<PublishReport>
    {
        public ReceiverContract Contract => contract;
        public EffectOutcome Apply(RequestKey key, PublishReport report, CancellationToken token)
        {
            Check(!useAsync, "unexpected sync dispatch");
            return send(key, report, token).GetAwaiter().GetResult();
        }

        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, PublishReport report, CancellationToken token)
        {
            Check(useAsync, "unexpected async dispatch");
            return new(send(key, report, token));
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
