using Immutive.StateMachines;
using Operations;

var transition = new Transition<Device.Station, Device.Release, Device.Dispense>(
    new(8), Device.Decide, s => s.Stock >= 0);
var release = new Operation<Device.Station, Device.Release, Device.Dispense>(
    transition, "release/v1",
    new Assumptions(TimeSpan.FromHours(48), TimeSpan.Zero, RecoveryWithinWindow: true),
    Guarantee.AtMostOnce);

foreach (int hours in new[] { 23, 24, 48 })
{
    var device = new Simulator();
    var journal = new OperationJournal<Device.Station, Device.Release, Device.Dispense>(
        "station-1", transition.Initial);
    var runner = release.Bind(journal, device, device);
    var first = await runner.ExecuteAsync("A", 0, new(3, GuardClosed: true));
    var next = runner.Execute("B", 0, new(1, GuardClosed: true));

    device.Hour = hours;
    var recovered = runner.Resume("A");
    Console.WriteLine($"{hours}h {first.Status} {next.Status} {recovered.Status} " +
        $"stock={runner.Current.State.Stock} writes={device.Writes}");
}

sealed class Simulator : TimeProvider, IReceiver<Device.Dispense>
{
    private readonly Dictionary<RequestKey, int> applied = new();
    public int Hour { get; set; }
    public int Writes { get; private set; }
    public ReceiverContract Contract => new(ReplaySafety.Deduplicated, TimeSpan.FromHours(24));
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddHours(Hour);

    public EffectOutcome Apply(RequestKey key, Device.Dispense effect, CancellationToken token)
    {
        if (!applied.TryGetValue(key, out int first) || Hour - first >= 24)
        {
            applied[key] = Hour;
            Writes++;
            return EffectOutcome.Unknown;
        }
        return EffectOutcome.Confirmed;
    }

    public async ValueTask<EffectOutcome> ApplyAsync(
        RequestKey key, Device.Dispense effect, CancellationToken token)
    {
        await Task.Yield();
        return Apply(key, effect, token);
    }
}
