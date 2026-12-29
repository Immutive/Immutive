// The application chooses the question and what counts as a visible revision.
// Updates cannot swap the question or inject evidence from another branch.
internal sealed partial class View<T>
{
    internal int Observed => query.Threshold == null ? Count : Answer ? 1 : 0;
    public Confirmation<T> Confirm(long at = 0, long? expiresAt = null, bool everyStep = false) =>
        new(this, at, expiresAt, everyStep);
}

internal sealed class Confirmation<T>
{
    public View<T> Current { get; }
    private readonly Receipt<int> receipt;
    private readonly bool everyStep;
    public bool ChangedAlongWay => receipt.EverChanged;

    internal Confirmation(View<T> view, long at, long? expiresAt, bool everyStep)
        : this(view, Receipt<int>.Confirm(view.Observed, at, expiresAt), everyStep) { }

    private Confirmation(View<T> view, Receipt<int> receipt, bool everyStep) =>
        (Current, this.receipt, this.everyStep) = (view, receipt, everyStep);

    public Confirmation<T> Set(int row, T value, long at = 0)
    {
        var next = Current.Set(row, value);
        return new(next, receipt.Observe(next.Observed, at), everyStep);
    }

    public bool NeedsReview(long now = 0) => !receipt.CanReuse(now, everyStep);
}
