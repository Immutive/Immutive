using Immutive.StateMachines;
using Trial;
using static Immutive.StateMachines.ExecutionStatus;
using Journal = Immutive.StateMachines.OperationJournal<Trial.Station,Usage.DeviceInput,Trial.Intent<Trial.StartMotor>>;

namespace Usage;

internal sealed class DeviceRecovery : IReceiver<StartMotor>
{
    public ReceiverContract Contract => default;
    private readonly List<(RequestKey, StartMotor)> starts = [];
    public EffectOutcome Apply(RequestKey key, StartMotor effect, CancellationToken token)
    {
        starts.Add((key, effect));
        return EffectOutcome.Confirmed;
    }

    public static void Run()
    {
        var spec = Workflows.Device(100);
        var device = new DeviceRecovery();
        var folder = Directory.CreateTempSubdirectory();
        var path = Path.Combine(folder.FullName, "device");
        try
        {
            using (var first = Journal.CreateFile(path, "motor", spec.Initial))
            {
                var run = spec.Bind("device/v1", first, device);
                if (run.Execute("prepare", 0, new Prepare()).Status != Completed ||
                    run.Execute("cancel", 1, new Cancel()).Status != Completed ||
                    run.Execute("again", 2, new Prepare()).Status != Completed ||
                    device.starts.Count != 0)
                    throw new Exception("Preparation changed the device.");
            }
            using (var file = Journal.OpenFile(path, "motor", spec.Initial))
            {
                var run = spec.Bind("device/v1", file, device);
                if (run.Current.State != new Station(Mode.Waiting, 2) ||
                    run.Execute("old", 3, new Ready(1)).Status != Rejected ||
                    run.Execute("ready", 3, new Ready(2)).Status != Completed ||
                    run.Execute("start", 4, new Start()).Status != Completed)
                    throw new Exception("Wrong reply after restart.");
            }
            using var last = Journal.OpenFile(path, "motor", spec.Initial);
            var recovered = spec.Bind("device/v1", last, device);
            if (recovered.Current.Version != 5 || recovered.Current.State != new Station(Mode.Running, 2) ||
                recovered.Execute("start", 4, new Start()).Status != Completed ||
                !device.starts.SequenceEqual([(new RequestKey("motor", "start"), new StartMotor(2))]))
                throw new Exception("Restart lost a confirmation or started twice.");
            Console.WriteLine("Device file reopened twice: stale reply rejected, started once with ticket 2.");
        }
        finally { File.Delete(path); folder.Delete(); }
    }
}
