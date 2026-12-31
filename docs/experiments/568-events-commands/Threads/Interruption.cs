namespace Trial;

internal static class Interruption
{
    private sealed class Device(bool protect)
    {
        private readonly Lock gate = new();
        private int cutoff;
        public bool Running { get; private set; }
        // The check and the physical application are one receiver-side operation.
        public bool Apply(MotorCommand command)
        {
            lock (gate)
            {
                if (command.Motion == Motion.Start)
                {
                    if (protect && command.Ticket <= cutoff) return false;
                    Running = true;
                }
                else
                {
                    cutoff = Math.Max(cutoff, command.Ticket);
                    Running = false;
                }
                return true;
            }
        }
    }

    public static async Task Run()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        foreach (var (workers, protect) in new[] { (1, true), (2, false), (2, true) })
            await PausedStart(workers, protect, deadline.Token);
        await Race(deadline.Token);
        var instance = DriveControl.Machine.CreateInstance();
        instance.Handle(new StartRequested(1));
        instance.TryRead(out _);
        instance.Handle(new Emergency());
        instance.TryRead(out _);
        instance.Handle(new Stopped(1));
        instance.Handle(new Reset(1));
        instance.Handle(new StartRequested(2, 1));
        if (instance.Handle(new Started(1)).Accepted || instance.Handle(new Stopped(1)).Accepted ||
            instance.Snapshot.State != new Drive(Mode.Starting, 2, 1) ||
            !instance.Handle(new Started(2)).Accepted || instance.Handle(new Started(2)).Accepted)
            throw new Exception("Old or duplicated receipt changed a newer generation");
        instance.Handle(new Emergency());
        if (instance.Handle(new Stopped(1)).Accepted ||
            instance.Snapshot.State != new Drive(Mode.Stopping, 2, 2) ||
            !instance.Handle(new Stopped(2)).Accepted || instance.Handle(new Stopped(2)).Accepted)
            throw new Exception("Old stop receipt cleared a newer pending stop");
    }

    private static async Task PausedStart(int workers, bool protect, CancellationToken token)
    {
        var instance = DriveControl.Machine.CreateInstance();
        var device = new Device(protect);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task Worker(int count)
        {
            for (int i = 0; i < count; i++)
            {
                var batch = await instance.ReadAsync(token);
                var c = batch.Commands.Single();
                if (c.Motion == Motion.Start)
                {
                    entered.SetResult();
                    await resume.Task.WaitAsync(token);
                    if (device.Apply(c) && instance.Handle(new Started(c.Ticket)).Accepted)
                        throw new Exception("Late receipt was accepted");
                }
                else if (!device.Apply(c) || !instance.Handle(new Stopped(c.Ticket)).Accepted)
                    throw new Exception("Stop failed");
            }
        }

        var first = Task.Run(() => Worker(workers == 1 ? 2 : 1), token);
        instance.Handle(new StartRequested(1));
        await entered.Task.WaitAsync(token);
        try
        {
            if (instance.Handle(new Emergency()).State.Mode != Mode.Stopping || first.IsCompleted)
                throw new Exception("Emergency interleaving failed");
            if (workers == 2) await Task.Run(() => Worker(1), token).WaitAsync(token);
            if (instance.Snapshot.State.Mode != (workers == 1 ? Mode.Stopping : Mode.Latched))
                throw new Exception("Unexpected progress while handler was paused");
            Console.Write($"Paused start, workers={workers}, cutoff={protect}: {instance.Snapshot.State.Mode}");
        }
        finally { resume.TrySetResult(); }
        await first.WaitAsync(token);
        if (instance.Snapshot.State.Mode != Mode.Latched || instance.TryRead(out _) ||
            device.Running != (workers == 2 && !protect))
            throw new Exception("Unexpected application order");
        Console.WriteLine($", after release: Latched, simulated motor running={device.Running}");
    }

    private static async Task Race(CancellationToken token)
    {
        // The barrier fixes an invocation window, not who wins. Check both serial
        // witnesses too; never depend on a wall-clock delay or scheduler fairness.
        const int n = 128;
        using var barrier = new Barrier(2);
        var instances = Enumerable.Range(0, n).Select(_ => DriveControl.Machine.CreateInstance()).ToArray();
        Task Submit(Signal input) => Task.Factory.StartNew(() =>
        {
            foreach (var instance in instances)
            {
                barrier.SignalAndWait(token);
                instance.Handle(input);
            }
        }, token, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        await Task.WhenAll(Submit(new StartRequested(1)), Submit(new Emergency())).WaitAsync(token);
        static void Check(Instance<Drive,Signal,MotorCommand> machine)
        {
            if (machine.Snapshot.State.Mode == Mode.Latched)
            {
                if (machine.Snapshot.Version != 1 || machine.TryRead(out _)) throw new Exception("After stop");
            }
            else if (machine.Snapshot != new Snapshot<Drive>(2, new(Mode.Stopping, 1, 1)) ||
                !machine.TryRead(out var a) || a.Version != 1 || a.Commands.Single() != new MotorCommand(Motion.Start, 1) ||
                !machine.TryRead(out var b) || b.Version != 2 || b.Commands.Single() != new MotorCommand(Motion.Stop, 1) ||
                machine.TryRead(out _)) throw new Exception("Torn or reordered update");
        }
        foreach (var instance in instances) Check(instance);
        foreach (bool startFirst in new[] { true, false })
        {
            var instance = DriveControl.Machine.CreateInstance();
            instance.Handle(startFirst ? new StartRequested(1) : new Emergency());
            instance.Handle(startFirst ? new Emergency() : new StartRequested(1));
            if (instance.Snapshot.State.Mode != (startFirst ? Mode.Stopping : Mode.Latched))
                throw new Exception("Wrong winner");
            Check(instance);
        }
        Console.WriteLine($"Start/emergency: {n} barrier races matched a legal order; both orders forced separately.");
    }
}
