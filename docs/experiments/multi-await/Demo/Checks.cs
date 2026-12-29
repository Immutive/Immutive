internal static class Checks
{
    static int assertions;
    static int scenarios;
    static string context = "";

    static void Require(bool ok, string why)
    {
        assertions++;
        if (!ok) throw new InvalidOperationException($"{context}: {why}");
    }

    static readonly Point[] order = [Point.OpenRead, Point.Read, Point.CloseRead,
                                     Point.OpenWrite, Point.Write, Point.Ack, Point.CloseWrite];

    enum ActionAt { Cancel, Compete, Edit, Reenter }

    // Literal observations, independent of the model and the port implementation.
    readonly record struct Expected(Verdict Answer, int Confirmed, int Version, int Draft,
                                    int Saved, int ServerVersion, int Reads, int Writes, int Rents);
    static readonly Expected saved = new(Verdict.Saved, 30, 2, 30, 30, 2, 1, 1, 2);
    static readonly Expected unknown = new(Verdict.Verify, 8, 1, 30, 30, 2, 1, 1, 2);

    static Expected Expect(Point at, ActionAt action) => (action, at) switch
    {
        (ActionAt.Cancel, Point.OpenRead) => new(Verdict.Cancelled, 8, 1, 30, 8, 1, 0, 0, 0),
        (ActionAt.Cancel, Point.Read) => new(Verdict.Cancelled, 8, 1, 30, 8, 1, 0, 0, 1),
        (ActionAt.Cancel, Point.CloseRead or Point.OpenWrite) =>
            new(Verdict.Cancelled, 8, 1, 30, 8, 1, 1, 0, 1),
        (ActionAt.Cancel, Point.Write) => new(Verdict.Cancelled, 8, 1, 30, 8, 1, 1, 0, 2),
        (ActionAt.Cancel, Point.Ack) => unknown,
        (ActionAt.Cancel, Point.CloseWrite) => saved,
        (ActionAt.Compete, Point.OpenRead or Point.Read) =>
            new(Verdict.Conflict, 8, 1, 30, 8, 2, 1, 0, 1),
        (ActionAt.Compete, Point.CloseRead or Point.OpenWrite or Point.Write) =>
            new(Verdict.Conflict, 8, 1, 30, 8, 2, 1, 1, 2),
        (ActionAt.Compete, Point.Ack or Point.CloseWrite) => saved with { ServerVersion = 3 },
        (ActionAt.Edit, Point.OpenRead or Point.Read or Point.CloseRead) =>
            new(Verdict.Edited, 8, 1, 12, 8, 1, 1, 0, 1),
        (ActionAt.Edit, Point.OpenWrite) => new(Verdict.Edited, 8, 1, 12, 8, 1, 1, 0, 2),
        (ActionAt.Edit, Point.Write or Point.Ack or Point.CloseWrite) => saved with { Draft = 12 },
        (ActionAt.Reenter, _) => saved,
        _ => throw new ArgumentOutOfRangeException()
    };

    static void Observe(Editor e, Store s, Verdict answer, Expected expected)
    {
        var actual = new Expected(answer, e.Confirmed, e.Version, e.Draft,
                                  s.Saved, s.Version, s.Reads, s.Writes, s.Rents);
        Require(actual == expected, $"expected {expected}, got {actual}");
        Require(!s.InUse && s.Returns == s.Rents && !e.Active && s.Waiting == Point.None, "lifetime");
        Require(e.Unconfirmed == (answer == Verdict.Verify), "uncertainty");
        scenarios++;
    }

    static async ValueTask<Verdict> Run(Variant variant, Editor e, Store s, bool sync,
                                         CancellationToken token = default)
    {
        if (sync) return Routes.Sync(variant, e, s, token);
        var pending = Routes.Async(variant, e, s, token);
        int index = -1;
        while (!pending.IsCompleted)
        {
            var point = s.Waiting;
            int next = Array.IndexOf(order, point);
            Require(next > index && (point & s.Pauses) != 0, "out of order or unexpected suspension");
            index = next;
            Require(e.Active && s.InUse == (point is not (Point.OpenRead or Point.OpenWrite)),
                    $"wrong ownership at {point}");
            s.Resume();
        }
        return await pending;
    }

    static async Task Matrix(Variant v)
    {
        // One sync path plus every subset of the seven possible transport delays.
        for (int mask = -1; mask <= (int)Point.All; mask++)
        {
            bool sync = mask == -1;
            Point pauses = sync ? Point.None : (Point)mask;
            foreach (var at in order)
            foreach (var action in Enum.GetValues<ActionAt>())
            {
                context = $"{v} mask={mask}, {action} at {at}";
                var e = new Editor(); e.Edit(30);
                var s = new Store { Pauses = pauses };
                using var cancel = new CancellationTokenSource();
                var expected = Expect(at, action);
                Point[] visits = (action, at, expected.Rents) switch
                {
                    (_, _, 0) => [Point.OpenRead],
                    (ActionAt.Cancel, Point.OpenWrite, _) => order[..4],
                    (_, _, 1) => order[..3],
                    (ActionAt.Edit, Point.OpenWrite, _) => [..order[..4], Point.CloseWrite],
                    (_, _, _) when expected.Answer is Verdict.Cancelled or Verdict.Conflict =>
                        [..order[..5], Point.CloseWrite],
                    _ => order
                };
                int seen = 0;
                s.OnPoint = point =>
                {
                    Require(seen < visits.Length && point == visits[seen++], "wrong external call order");
                    Require(e.Active && s.InUse == (point is not (Point.OpenRead or Point.OpenWrite)),
                            $"lease at {point}");
                    if (point != at) return;
                    switch (action)
                    {
                        case ActionAt.Cancel: cancel.Cancel(); break;
                        case ActionAt.Compete: s.Compete(); break;
                        case ActionAt.Edit: e.Edit(12); break;
                        case ActionAt.Reenter:
                            Require(Routes.Sync(v, e, s, default) == Verdict.Busy, "re-entry");
                            break;
                    }
                };
                var result = await Run(v, e, s, sync, cancel.Token);
                Require(seen == visits.Length && (s.Visited & at) != 0, "injection point not visited");
                Require(s.Paused == (pauses & s.Visited), "skipped wait");
                Observe(e, s, result, expected);
            }
        }
    }

    static async Task EdgeCases(Variant v, bool sync, Point pauses)
    {
        context = $"{v}, sync={sync}, pauses={pauses}";
        foreach (int q in new[] { int.MinValue, 0, 31, 100, 101, int.MaxValue })
        {
            var editor = new Editor(); editor.Edit(q);
            var store = new Store { Pauses = pauses };
            var expected = q is 31 or 100
                ? new Expected(Verdict.InsufficientStock, 8, 1, q, 8, 1, 1, 0, 1)
                : new Expected(Verdict.InvalidQuantity, 8, 1, q, 8, 1, 0, 0, 0);
            Observe(editor, store, await Run(v, editor, store, sync), expected);
        }

        var e = new Editor(); e.Edit(30);
        var s = new Store { Pauses = pauses };
        Observe(e, s, await Run(v, e, s, sync, new CancellationToken(true)),
                new(Verdict.Cancelled, 8, 1, 30, 8, 1, 0, 0, 0));
        s.OnPoint = p => { if (p == Point.OpenWrite) { e.Edit(12); e.Edit(30); } };
        Observe(e, s, await Run(v, e, s, sync), new(Verdict.Edited, 8, 1, 30, 8, 1, 1, 0, 2));

        e = new Editor(); e.Edit(30);
        s = new Store { Pauses = pauses, LoseReply = true };
        Observe(e, s, await Run(v, e, s, sync), unknown);
        var original = e.Pending;
        var prior = s.Lookup(original);
        Require(!e.AcceptRefresh(new Snapshot(2, 40, 10, 30)), "refresh cannot resolve a lost reply");
        e.Edit(12);
        Observe(e, s, await Run(v, e, s, sync), unknown with { Draft = 12 });
        Require(e.Complete(original, new Receipt(original with { Id = new OperationId(93) },
                Delivery.Written, 2)) == Verdict.Stale && e.Unconfirmed, "foreign reply");
        Require(e.Complete(original, new Receipt(original, Delivery.Written, 99)) == Verdict.Stale &&
                e.Unconfirmed, "impossible confirmed version");
        Require(e.Complete(original, prior) == Verdict.Saved && e.Confirmed == 30 && e.Draft == 12,
                "reconcile by ID");
        s.LoseReply = false;
        s.OnPoint = point =>
        {
            if (point == Point.Write)
                Require(e.Complete(e.Pending, prior) == Verdict.Stale, "old reply for a new request");
        };
        Observe(e, s, await Run(v, e, s, sync), new(Verdict.Saved, 12, 3, 12, 12, 3, 2, 2, 4));

        e = new Editor(); e.Edit(30);
        s = new Store { Pauses = pauses };
        s.OnPoint = p => { if (p == Point.CloseRead) s.Compete(); };
        Observe(e, s, await Run(v, e, s, sync), new(Verdict.Conflict, 8, 1, 30, 8, 2, 1, 1, 2));
        s.OnPoint = null;
        Snapshot refresh;
        using (var reader = s.OpenRead(default)) refresh = reader.Read(default);
        Require(e.AcceptRefresh(refresh) && e.Draft == 30 && e.Version == 2, "accept fresh stock");
        Observe(e, s, await Run(v, e, s, sync), new(Verdict.Saved, 30, 3, 30, 30, 3, 3, 2, 5));
        Require(!e.AcceptRefresh(refresh) && e.Version == 3, "reject older snapshot");

        using var source = new CancellationTokenSource();
        e = new Editor(); e.Edit(30);
        s = new Store { Pauses = pauses };
        s.OnPoint = p =>
        {
            if (p != Point.Ack) return;
            source.Cancel();
            source.Token.ThrowIfCancellationRequested();
        };
        try { await Run(v, e, s, sync, source.Token); throw new Exception("swallowed cancellation after dispatch"); }
        catch (OperationCanceledException ex) when (ex.CancellationToken == source.Token) { }
        Observe(e, s, await Run(v, e, s, sync), unknown);
        Require(e.Complete(e.Pending, s.Lookup(e.Pending)) == Verdict.Saved, "lookup after cancellation");

        foreach (var point in order)
        {
            e = new Editor(); e.Edit(30);
            s = new Store { Pauses = pauses };
            s.OnPoint = p => { if (p == point) throw new IOException("fault"); };
            try { await Run(v, e, s, sync); throw new Exception($"fault lost at {point}"); }
            catch (IOException ex) when (ex.Message == "fault") { }
            Require(!s.InUse && s.Rents == s.Returns && !e.Active && s.Waiting == Point.None, "fault scope");
            Require(e.Unconfirmed == (point is Point.Write or Point.Ack), "fault stage");
            Require(e.Confirmed == (point == Point.CloseWrite ? 30 : 8), "fault confirmed");
            Require(s.Saved == (point is Point.Ack or Point.CloseWrite ? 30 : 8), "fault saved");
            if (e.Unconfirmed)
                Require(e.Complete(e.Pending, s.Lookup(e.Pending)) ==
                    (point == Point.Ack ? Verdict.Saved : Verdict.Retry), "lookup after exception");
            scenarios++;
        }
    }

    public static async Task All()
    {
        var store = new Store();
        var first = store.OpenRead(default);
        var alias = first;
        first.Dispose();
        using (var next = store.OpenRead(default))
        {
            try { alias.Dispose(); throw new Exception("old alias released new lease"); }
            catch (ObjectDisposedException) { Require(store.InUse, "generation guard"); }
            try { alias.Read(default); throw new Exception("stale alias read"); }
            catch (ObjectDisposedException) { Require(store.Reads == 0, "stale read"); }
        }
        Require(store.Rents == 2 && store.Returns == 2, "balance");
        var hand = typeof(Hand).GetMethod(nameof(Hand.Save))!.GetMethodBody()!.GetILAsByteArray()!;
        var sync = typeof(Workflow).GetMethod(nameof(Workflow.Save))!.GetMethodBody()!.GetILAsByteArray()!;
        Console.WriteLine($"Hand and derived sync IL byte-identical: {hand.SequenceEqual(sync)}");
        foreach (var variant in Enum.GetValues<Variant>())
        {
            await Matrix(variant);
            await EdgeCases(variant, true, Point.None);
            await EdgeCases(variant, false, Point.None);
            await EdgeCases(variant, false, Point.All);
            Console.WriteLine($"PASS {variant}");
        }
        Console.WriteLine($"PASS {scenarios} scenarios, {assertions} assertions");
    }
}
