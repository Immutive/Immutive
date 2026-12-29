using Decision = Step<Command, Verdict>;

public enum Verdict
{
    InvalidQuantity, InsufficientStock, Busy, Cancelled, Saved, Retry, Verify, Stale
}

public enum Phase { Ready, Saving, Unconfirmed }
public enum Delivery { Unknown, NotSent, CancelledBeforeSend, Written }
public readonly record struct Receipt(Command Request, Delivery Status);
public readonly record struct OperationId(long Value);
public readonly record struct Command(OperationId Id, int Quantity);

// One SKU, one editor, one writer. A submitted quantity and a later draft are distinct.
public readonly record struct Model(int Stock, int Others, int Confirmed, int Draft,
                                    Phase Phase, Command Pending)
{
    public Decision Decide(bool cancelled, out Model next)
    {
        next = this;
        if (Phase == Phase.Saving) return Decision.Stop(Verdict.Busy);
        if (Phase == Phase.Unconfirmed) return Decision.Stop(Verdict.Verify);
        if (cancelled) return Decision.Stop(Verdict.Cancelled);
        if (Draft is < 1 or > 100) return Decision.Stop(Verdict.InvalidQuantity);
        if (Draft > Stock - Others) return Decision.Stop(Verdict.InsufficientStock);

        var command = new Command(new OperationId(checked(Pending.Id.Value + 1)), Draft);
        next = this with { Phase = Phase.Saving, Pending = command };
        return Decision.Send(command);
    }

    // Unnamed enum values still throw. Missing named cases are errors (CS8509).
#pragma warning disable CS8524
    public (Model State, Verdict Verdict) Update(Command command, Receipt receipt)
    {
        if (Phase == Phase.Ready || command != Pending || command != receipt.Request)
            return (this, Verdict.Stale);
        return receipt.Status switch
        {
            Delivery.Written => (this with { Confirmed = command.Quantity, Phase = Phase.Ready }, Verdict.Saved),
            Delivery.NotSent => (this with { Phase = Phase.Ready }, Verdict.Retry),
            Delivery.CancelledBeforeSend => (this with { Phase = Phase.Ready }, Verdict.Cancelled),
            Delivery.Unknown => (this with { Phase = Phase.Unconfirmed }, Verdict.Verify)
        };
    }
#pragma warning restore CS8524
}

// The mutable boundary serializes events on a single UI lane, including inline re-entry.
public sealed class Editor : IOperation<Command, Receipt, Verdict>
{
    Model state = new(40, 10, 8, 8, Phase.Ready, default);
    public Model Snapshot => state;
    public int Confirmed => state.Confirmed;
    public int Draft => state.Draft;
    public Phase Phase => state.Phase;
    public Command Pending => state.Pending;
    public bool Active { get; private set; }

    public void Edit(int quantity) => state = state with { Draft = quantity };

    public Decision Begin(CancellationToken token)
    {
        if (Active) return Decision.Stop(Verdict.Busy);
        var step = state.Decide(token.IsCancellationRequested, out var next);
        state = next;
        Active = state.Phase == Phase.Saving;
        return step;
    }

    public Verdict Complete(Command command, Receipt receipt)
    {
        var update = state.Update(command, receipt);
        state = update.State;
        return update.Verdict;
    }

    public void Interrupted(Command command)
    {
        if (state.Pending != command) return;
        if (state.Phase == Phase.Saving) state = state with { Phase = Phase.Unconfirmed };
        Active = false;
    }
}
