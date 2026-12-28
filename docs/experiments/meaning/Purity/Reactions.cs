// A synchronous, single-writer adapter. Snapshots themselves hold no subscriptions.
// Observers are assumed not to throw. There is no queue, scheduler or event log.
internal sealed class Totals(Pricing.Snapshot current) : IObservable<decimal>
{
    private readonly List<IObserver<decimal>> observers = [];
    public Pricing.Snapshot Current { get; private set; } = current;
    private bool publishing;

    public IDisposable Subscribe(IObserver<decimal> observer)
    {
        observers.Add(observer);
        return new Subscription(() => observers.Remove(observer));
    }

    public Pricing.Snapshot Publish(Order next)
    {
        if (publishing) throw new InvalidOperationException("Recursive publish");
        publishing = true;
        try
        {
            // An exception in the query leaves the previous snapshot installed.
            Current = Current.Update(next);
            if (Current.Changed)
                foreach (var observer in observers.ToArray()) observer.OnNext(Current.Total);
            return Current;
        }
        finally { publishing = false; }
    }

    private sealed class Subscription(Action release) : IDisposable
    {
        private Action? cancel = release;
        public void Dispose() { cancel?.Invoke(); cancel = null; }
    }
}

internal sealed class Log : IObserver<decimal>
{
    public List<decimal> Values { get; } = [];
    public void OnNext(decimal value) => Values.Add(value);
    public void OnError(Exception error) => throw error;
    public void OnCompleted() { }
}

// Same scalar Derive generator as #290. The application decides which
// information matters: here a whole-yen threshold and an explicit waiver.
internal readonly record struct Decision(int Yen, int Limit, bool Waived);

[Derive]
internal static partial class Review
{
    public static bool Over(Decision state) => state.Yen > state.Limit;
    public static bool Required(Decision state) => Over(state) && !state.Waived;
}
