using System.Globalization;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Workflows.Device;

namespace WorkflowLab;

// One browser tab owns the journal. The simulated receiver keeps its own last receipt.
internal sealed class AxisSession : IDisposable
{
    private readonly OperationJournal<Axis, Move, Motion> journal = new("axis", Transition.Initial);
    private readonly Actuator device = new();
    private readonly BoundOperation<Axis, Move, Motion> runner;
    private long nextId;

    public AxisSession() => runner = Transition.AsOperation("axis/v1").Bind(journal, device);

    public int Position => journal.Current.State.Position;
    public int ActualPosition => device.Receipt?.Motion.To ?? Transition.Initial.Position;
    public int Moves => device.Moves;
    public bool Pending => journal.Pending is not null;
    public string Csv => device.Csv;
    public long Version => journal.Current.Version;

    public ExecutionStatus Move(int target, int speed, bool guardClosed, bool loseReply)
    {
        device.LoseReply = loseReply;
        var id = (++nextId).ToString(CultureInfo.InvariantCulture);
        return runner.Execute(id, Version, new(target, speed, guardClosed)).Status;
    }

    public ExecutionStatus Reconcile()
    {
        if (journal.Pending is not { } pending) return ExecutionStatus.NotFound;
        var review = runner.RequestReview(pending.Key, pending.Version);
        if (review.Status != ExecutionStatus.NeedsReview) return review.Status;

        // A matching position alone cannot prove which request moved the device.
        if (device.Receipt is not { } receipt || receipt.Key != pending.Key || receipt.Motion != pending.Effect)
            return ExecutionStatus.NeedsReview;

        return runner.Resolve(new(receipt.Key, pending.Version, Resolution.Applied,
            $"axis/receipts/{receipt.Key.RequestId}")).Status;
    }

    public void Dispose() => journal.Dispose();

    private sealed class Actuator : IReceiver<Motion>
    {
        public ReceiverContract Contract => new(ReplaySafety.None);
        public bool LoseReply { get; set; }
        public int Moves { get; private set; }
        public string Csv { get; private set; } = "";
        public (RequestKey Key, Motion Motion)? Receipt { get; private set; }

        public EffectOutcome Apply(RequestKey key, Motion motion, CancellationToken cancellationToken)
        {
            Csv = Simulate(motion);
            Receipt = (key, motion);
            Moves++;
            return LoseReply ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
        }
    }
}
