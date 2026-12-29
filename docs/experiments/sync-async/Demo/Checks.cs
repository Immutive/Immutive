// Literal expectations. Each lane is checked independently of the baseline.
internal static class Checks
{
    static int assertions;

    static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
        assertions++;
    }

    static void State(Editor e, Store s, int confirmed, int draft, int saved, int sends,
                      int rents, Phase phase = Phase.Ready)
    {
        Require((e.Confirmed, e.Draft, s.Saved, s.Sends, e.Phase) ==
                (confirmed, draft, saved, sends, phase), $"state: {e.Snapshot}, {s.Saved}, {s.Sends}");
        Require(!e.Active && !s.InUse && s.Rents == rents && s.Returns == rents,
                "scope or release count");
    }

    static async ValueTask<Verdict> Run(Variant variant, Mode mode, Editor e, Store s,
                                        CancellationToken token = default, Action? during = null)
    {
        s.Pause = mode == Mode.Paused;
        if (mode == Mode.Sync) return Routes.Sync(variant, e, s, token);
        var result = Routes.Async(variant, e, s, token);
        if (s.Waiting)
        {
            Require(s.Pause && !result.IsCompleted && s.InUse && e.Active, "must suspend inside scope");
            during?.Invoke();
            s.Resume();
        }
        else Require(result.IsCompleted, "immediate path suspended");
        return await result;
    }

    static async Task Cases(Variant v, Mode m)
    {
        var e = new Editor();
        var s = new Store();
        foreach (int quantity in new[] { int.MinValue, 0, 31, 100, 101, int.MaxValue })
        {
            e.Edit(quantity);
            Require(await Run(v, m, e, s) ==
                    (quantity is 31 or 100 ? Verdict.InsufficientStock : Verdict.InvalidQuantity), "rules");
            State(e, s, 8, quantity, 8, 0, 0);
        }

        e.Edit(30);
        Require(await Run(v, m, e, s, new CancellationToken(true)) == Verdict.Cancelled, "before rent");
        State(e, s, 8, 30, 8, 0, 0);
        s.Fault = Fault.BeforeSend;
        Require(await Run(v, m, e, s) == Verdict.Retry, "not sent");
        State(e, s, 8, 30, 8, 0, 1);
        s.Fault = Fault.None;
        Require(await Run(v, m, e, s) == Verdict.Saved, "retry");
        State(e, s, 30, 30, 30, 1, 2);

        // A callback before Send returns can invoke the same operation even with no await.
        e = new Editor(); s = new Store();
        e.Edit(30);
        s.BeforeWrite = () =>
        {
            Require(e.Phase == Phase.Saving && s.InUse, "publish before dispatch");
            e.Edit(12);
            Require(Routes.Sync(v, e, s, default) == Verdict.Busy, "re-entry");
        };
        Require(await Run(v, m, e, s) == Verdict.Saved, "original reply");
        State(e, s, 30, 12, 30, 1, 1);

        e = new Editor(); s = new Store { Fault = Fault.Lost };
        e.Edit(30);
        Require(await Run(v, m, e, s) == Verdict.Verify, "lost after commit");
        var old = e.Pending;
        State(e, s, 8, 30, 30, 1, 1, Phase.Unconfirmed);
        e.Edit(17);
        Require(await Run(v, m, e, s) == Verdict.Verify, "no blind retry");
        State(e, s, 8, 17, 30, 1, 1, Phase.Unconfirmed);
        var oldReceipt = s.Lookup(old);
        var other = old with { Id = new OperationId(900) };
        Require(e.Complete(other, new Receipt(other, Delivery.Written)) == Verdict.Stale,
                "wrong operation with identical quantity");
        Require(e.Complete(old, s.Lookup(old)) == Verdict.Saved, "authoritative receipt");
        State(e, s, 30, 17, 30, 1, 1);
        s.Fault = Fault.None;
        s.BeforeWrite = () =>
        {
            var snapshot = e.Snapshot;
            Require(e.Complete(e.Pending, oldReceipt) == Verdict.Stale && snapshot == e.Snapshot,
                    "old receipt paired with the current request");
            Require(e.Complete(old, oldReceipt) == Verdict.Stale && snapshot == e.Snapshot,
                    "stale reply during later request");
        };
        Require(await Run(v, m, e, s) == Verdict.Saved, "new order");
        Require(e.Complete(old, oldReceipt) == Verdict.Stale, "stale reply after success");
        State(e, s, 17, 17, 17, 2, 2);

        using var cancellation = new CancellationTokenSource();
        s = new Store { AfterWrite = cancellation.Cancel };
        e = new Editor(); e.Edit(30);
        Require(await Run(v, m, e, s, cancellation.Token) == Verdict.Verify, "cancel after write");
        State(e, s, 8, 30, 30, 1, 1, Phase.Unconfirmed);
        Require(e.Complete(e.Pending, s.Lookup(e.Pending)) == Verdict.Saved, "cancel then look up");
        State(e, s, 30, 30, 30, 1, 1);

        foreach (var fault in new[] { Fault.ThrowBefore, Fault.ThrowAfter, Fault.ThrowOnReturn })
        {
            s = new Store { Fault = fault }; e = new Editor(); e.Edit(30);
            try
            {
                await Run(v, m, e, s);
                throw new Exception("unexpected exception swallowed");
            }
            catch (IOException ex) when (ex.Message == fault.ToString()) { }
            bool written = fault != Fault.ThrowBefore;
            bool known = fault == Fault.ThrowOnReturn;
            State(e, s, known ? 30 : 8, 30, written ? 30 : 8, written ? 1 : 0, 1,
                  known ? Phase.Ready : Phase.Unconfirmed);
            if (!known)
            {
                Require(e.Complete(e.Pending, s.Lookup(e.Pending)) == (written ? Verdict.Saved : Verdict.Retry),
                        "definitive lookup after exception");
                State(e, s, written ? 30 : 8, 30, written ? 30 : 8, written ? 1 : 0, 1);
            }
        }

        if (m != Mode.Paused) return;
        using var before = new CancellationTokenSource();
        s = new Store(); e = new Editor(); e.Edit(30);
        Require(await Run(v, m, e, s, before.Token, before.Cancel) == Verdict.Cancelled, "cancel inside");
        State(e, s, 8, 30, 8, 0, 1);

        e.Edit(30);
        var disposal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s.DelayReturn = disposal.Task;
        var pending = Routes.Async(v, e, s, default);
        Require(s.Waiting && !pending.IsCompleted && e.Phase == Phase.Saving, "missing suspension");
        e.Edit(12);
        Require(await Routes.Async(v, e, s, default) == Verdict.Busy, "second writer");
        s.Resume();
        Require(!pending.IsCompleted && e.Active && s.InUse && s.Returns == 1,
                "outer operation finished before async disposal");
        Require(await Routes.Async(v, e, s, default) == Verdict.Busy, "writer during disposal");
        disposal.SetResult();
        Require(await pending == Verdict.Saved, "dispose completed");
        State(e, s, 30, 12, 30, 1, 2);
    }

    public static async Task All()
    {
        // A C# value can be copied outside [DeriveAsync]. The owner must check the generation.
        var store = new Store();
        var original = store.Rent();
        var copy = original;
        original.Dispose();
        using (var next = store.Rent())
        {
            try { copy.Dispose(); throw new Exception("stale owner released a new lease"); }
            catch (ObjectDisposedException) { Require(store.InUse && store.Returns == 1, "generation guard"); }
            try { copy.Send(default, default); throw new Exception("use after release"); }
            catch (ObjectDisposedException) { Require(store.Sends == 0, "stale write"); }
        }
        Require(store.Returns == 2, "balanced pool");

        var hand = typeof(Hand).GetMethod(nameof(Hand.Save))!.GetMethodBody()!.GetILAsByteArray()!;
        var sync = typeof(Workflow).GetMethod(nameof(Workflow.Save))!.GetMethodBody()!.GetILAsByteArray()!;
        Console.WriteLine($"Hand and derived sync IL byte-identical: {hand.SequenceEqual(sync)}");
        foreach (var variant in Enum.GetValues<Variant>())
        foreach (var mode in Enum.GetValues<Mode>())
        {
            await Cases(variant, mode);
            Console.WriteLine($"PASS {variant} {mode}");
        }
        Console.WriteLine($"PASS {assertions} assertions");
    }
}
