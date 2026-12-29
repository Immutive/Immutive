public enum Verdict
{
    Busy, InvalidQuantity, InsufficientStock, Cancelled, Edited, Conflict, Verify, Retry, Saved, Stale
}

public readonly record struct OperationId(long Value);
public readonly record struct Intent(OperationId Id, long Revision, int Quantity);
public readonly record struct Snapshot(int Version, int Stock, int Others, int Confirmed);
public readonly record struct Change(OperationId Id, long Revision, int Quantity, int ExpectedVersion);
public enum Delivery { Unknown, NotSent, CancelledBeforeWrite, Conflict, Written }
public readonly record struct Receipt(Change Request, Delivery Status, int Version);

// The decision depends on the captured intent, the independent draft generation,
// and the observed version. Nothing in this value owns a lease.
public readonly record struct Model(int Confirmed, int Version, int Draft, long Revision)
{
    public Verdict? Reject(Intent intent, Snapshot stock, bool cancelled)
    {
        if (cancelled) return Verdict.Cancelled;
        if (Revision != intent.Revision) return Verdict.Edited;
        if (Version != stock.Version) return Verdict.Conflict;
        if (intent.Quantity > stock.Stock - stock.Others) return Verdict.InsufficientStock;
        return null;
    }

    public Model Confirm(Change submitted, int version) =>
        this with { Confirmed = submitted.Quantity, Version = version };
}

// Serialized UI adapter. Active covers the entire scope, including async disposal.
// Unconfirmed covers only a dispatched request without a definitive reply.
public sealed partial class Editor : IFlow<Intent, Snapshot, Change, Receipt, Verdict>
{
    Model state = new(8, 1, 8, 0);
    long sequence;
    public int Confirmed => state.Confirmed;
    public int Version => state.Version;
    public int Draft => state.Draft;
    public Change Pending { get; private set; }
    public bool Active { get; private set; }
    public bool Dispatched { get; private set; }
    public bool Unconfirmed { get; private set; }

    public void Edit(int quantity) =>
        state = state with { Draft = quantity, Revision = checked(state.Revision + 1) };

    // Explicitly accept a freshly read baseline after conflict. Never retry on the user's behalf.
    public bool AcceptRefresh(Snapshot snapshot)
    {
        if (Active || Unconfirmed || snapshot.Version <= Version) return false;
        state = state with { Confirmed = snapshot.Confirmed, Version = snapshot.Version };
        return true;
    }

    public bool TryBegin(CancellationToken token, out Intent intent, out Verdict stop)
    {
        intent = default;
        if (Active) stop = Verdict.Busy;
        else if (Unconfirmed && Lane != Lane.RetryWhilePending) stop = Verdict.Verify;
        else if (token.IsCancellationRequested) stop = Verdict.Cancelled;
        else if (Draft is < 1 or > 100) stop = Verdict.InvalidQuantity;
        else
        {
            intent = new Intent(new OperationId(checked(++sequence)), state.Revision, Draft);
            Active = true;
            stop = default;
            return true;
        }
        return false;
    }

    public bool Plan(Intent intent, Snapshot snapshot, CancellationToken token, out Change change, out Verdict stop)
    {
        change = default;
        if (state.Reject(intent, snapshot, token.IsCancellationRequested) is { } rejection)
        {
            stop = rejection;
            return false;
        }
        change = new Change(intent.Id, intent.Revision, intent.Quantity, snapshot.Version);
        stop = default;
        return true;
    }

    public bool TryDispatch(Change change, CancellationToken token, out Verdict stop)
    {
        if (token.IsCancellationRequested) stop = Verdict.Cancelled;
        else if (state.Revision != change.Revision) stop = Verdict.Edited;
        else
        {
            Pending = change;
            Dispatched = true;
            Unconfirmed = true;
            stop = default;
            return true;
        }
        return false;
    }

    public Verdict Complete(Change change, Receipt receipt)
    {
        if (!Unconfirmed || Pending != change || receipt.Request != change ||
            (receipt.Status == Delivery.Written && receipt.Version != checked(change.ExpectedVersion + 1)))
            return Verdict.Stale;

        // CS8509 remains an error when a new named outcome is omitted.
#pragma warning disable CS8524
        var verdict = receipt.Status switch
        {
            Delivery.Written => Verdict.Saved,
            Delivery.NotSent => Verdict.Retry,
            Delivery.CancelledBeforeWrite => Verdict.Cancelled,
            Delivery.Conflict => Verdict.Conflict,
            Delivery.Unknown => Verdict.Verify
        };
#pragma warning restore CS8524
        if (verdict == Verdict.Saved)
        {
            if (!Active && Lane is Lane.UseDraft or Lane.SharedSync or Lane.SharedAsync)
                change = change with { Quantity = Draft };
            state = state.Confirm(change, receipt.Version);
        }
        Unconfirmed = verdict == Verdict.Verify;
        return verdict;
    }

    public Verdict Cancelled() => Verdict.Cancelled;
    public void End() => Active = Dispatched = false;
}
