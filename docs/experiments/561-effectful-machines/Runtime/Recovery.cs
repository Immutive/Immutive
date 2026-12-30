using Immutive.StateMachines;
using static Immutive.StateMachines.ExecutionStatus;
using static Trial.ReportCommand;
using Record = Immutive.StateMachines.JournalEntry<Trial.Document, Trial.ReportCommand, Trial.Intent<Trial.PublishReport>>;
using Journal = Immutive.StateMachines.OperationJournal<Trial.Document, Trial.ReportCommand, Trial.Intent<Trial.PublishReport>>;

namespace Trial;

static class Recovery
{
    public static void Run()
    {
        using (var invalid = new Journal("wrong", new(Phase.Approved, Copy.A)))
            Fails<ArgumentException>(() => Samples.Reports.Bind("x", invalid, new Counted()));
        using (var invalid = new OperationJournal<Station,DeviceCommand,Intent<StartMotor>>("wrong", new(Mode.Ready,0)))
            Fails<ArgumentException>(() => Samples.Device.Bind("x", invalid, new SimulatedMotor()));
        CompareLocal();
        foreach (bool local in new[] { true, false })
            foreach (int position in new[] { 1, 2 })
                foreach (bool persisted in new[] { true, false })
                    Interrupted(local, position, persisted);
        Console.WriteLine("8 simulated write failures: before/after both records, local and external.");
        Reopen();
        FalsePromise();
        RealDeviceRule();
    }

    // Baseline: one policy for both local and external work. Kill after recording the intent.
    static void CompareLocal()
    {
        List<Record> log = [];
        var sink = new Sink();
        var one = new Operation<Document,ReportCommand,Intent<PublishReport>>(Samples.Reports.Compile(), "one");
        using (var j = new Journal("one", Samples.Reports.Initial, e => { log.Add(e); throw new IOException(); }))
            Fails<IOException>(() => one.Bind(j, sink).Execute("approval", 0, Approve));
        using var reopened = new Journal("one", Samples.Reports.Initial, log.Add, log);
        Check(one.Bind(reopened, sink).Resume("approval").Status == NeedsReview);
        Check(sink.Calls == 0);
        Console.WriteLine("Single-policy control: local approval stranded in NeedsReview without a physical send.");
    }
    sealed class Sink : IReceiver<Intent<PublishReport>>
    {
        public ReceiverContract Contract => default;
        public int Calls;
        public EffectOutcome Apply(RequestKey key, Intent<PublishReport> effect, CancellationToken token)
        {
            Calls++;
            return EffectOutcome.Confirmed;
        }
    }

    static void Interrupted(bool local, int position, bool persisted)
    {
        var spec = Samples.Reports;
        List<Record> log = [];
        var receiver = new Counted();
        // Inject one exception immediately before or after the indicated append.
        int target = (local ? 0 : 2) + position;
        void Append(Record entry)
        {
            bool atFault = log.Count + 1 == target;
            if (!atFault || persisted) log.Add(entry);
            if (atFault) throw new IOException("write failed");
        }
        var input = local ? Approve : Publish;
        int version = local ? 0 : 1;
        using (var j = new Journal("id", spec.Initial, Append))
        {
            var first = spec.Bind("report", j, receiver);
            if (!local) Check(first.Execute("approval", 0, Approve).Status == Completed);
            Fails<IOException>(() => first.Execute("test", version, input));
            Fails<InvalidOperationException>(() => _ = j.Current);
        }

        using var reopened = new Journal("id", spec.Initial, log.Add, log);
        var runner = spec.Bind("report", reopened, receiver);
        var receipt = runner.Resume("test");
        if (position == 1 && !persisted)
        {
            Check(receipt.Status == NotFound && runner.Current.Version == version && receiver.Calls == 0);
            receipt = runner.Execute("test", version, input);
        }
        if (!local && (position == 1 && persisted || position == 2 && !persisted))
        {
            Check(receipt.Status == NeedsReview && runner.Current.Version == version);
            // An independent receiver log plus a fence is assumed here. Never infer this from silence.
            var conclusion = position == 2 ? Resolution.Applied : Resolution.NotAppliedAndFenced;
            receipt = runner.Resolve(new(new("id", "test"), version, conclusion, "simulated ledger + fence"));
            if (position == 1)
            {
                Check(receipt.Status == NotApplied && receiver.Calls == 0);
                Check(runner.Current.State.Phase == Phase.Approved && runner.Current.Version == version+1);
                Check(runner.Execute("test", version, input).Status == NotApplied && receiver.Calls == 0);
                return;
            }
        }
        Check(receipt.Status == Completed && runner.Current.Version == version+1);
        Check(runner.Current.State.Phase == (local ? Phase.Approved : Phase.Published));
        Check(runner.Execute("test", version, input).Status == Completed && receiver.Calls == (local ? 0 : 1));
    }

    // Exercise real file serialization of both variants, including reopening an uncertain send.
    static void Reopen()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string path = Path.Combine(folder, "journal");
        var spec = Samples.Reports;
        var receiver = new Counted { LoseFirst = true };
        try
        {
            using (var file = Journal.CreateFile(path, "book", spec.Initial))
            {
                var first = spec.Bind("report", file, receiver);
                Check(first.Execute("edit", 0, EditB).Status == Completed);
                Check(first.Execute("approve", 1, Approve).Status == Completed);
                Check(first.Execute("pub", 2, Publish).Status == Uncertain);
            }
            using (var file = Journal.OpenFile(path, "book", spec.Initial))
            {
                var pending = file.Pending!.Value;
                Check(pending.Effect.Value.Copy == Copy.B && pending.Before.Phase == Phase.Approved &&
                    pending.After.Phase == Phase.Published && file.Current.Version == 2);
                Check(spec.Bind("changed", file, receiver).Resume("pub").Status == Conflict);
                var runner = spec.Bind("report", file, receiver);
                Check(runner.Resume("pub").Status == NeedsReview && receiver.Calls == 1);
                Check(runner.Resolve(new(new("wrong", "pub"), 2, Resolution.Applied, "proof")).Status == Conflict);
                Check(runner.Resolve(new(pending.Key, 2, Resolution.Applied, "ledger:receipt-1")).Status == Completed);
            }
            using (var file = Journal.OpenFile(path, "book", spec.Initial))
            {
                var runner = spec.Bind("report", file, receiver);
                Check(runner.Resume("approve").State.Phase == Phase.Approved);
                Check(runner.Resume("pub").State == new Document(Phase.Published, Copy.B));
                Check(runner.Current.Version == 3 && runner.Current.State.Phase == Phase.Published);
                Check(file.FindResolution("pub")?.Reference == "ledger:receipt-1" && receiver.Calls == 1);
            }
            Console.WriteLine("File reopened twice: plan B, changed definition refused, review confirmed, one publication.");
        }
        finally { File.Delete(path); Directory.Delete(folder); }
    }

    static void FalsePromise()
    {
        // Declaration says "deduplicated". This counter deliberately applies the same key twice.
        var receiver = new Counted { LoseFirst = true, Contract = new(ReplaySafety.Deduplicated, TimeSpan.FromHours(1)) };
        using var journal = new Journal("bad", Samples.Reports.Initial);
        var runner = Samples.Reports.Bind("v1", journal, receiver, new(TimeSpan.FromMinutes(1), TimeSpan.Zero, true));
        Check(runner.ExternalContract.CompletionSupported);
        Check(runner.Execute("approve", 0, Approve).Status == Completed);
        Check(runner.Execute("pub", 1, Publish).Status == Uncertain);
        Check(runner.Resume("pub").Status == Completed && receiver.Calls == 2);
        Console.WriteLine("False promise control: Completed, two physical publications despite one ID.");
    }

    static void RealDeviceRule()
    {
        var device = Samples.Device;
        using var journal = new OperationJournal<Station,DeviceCommand,Intent<StartMotor>>("test", device.Initial);
        var motor = new SimulatedMotor();
        var runner = device.Bind("device", journal, motor);
        foreach (var command in new[] { DeviceCommand.Prepare, DeviceCommand.Cancel, DeviceCommand.Prepare,
            DeviceCommand.Ready1, DeviceCommand.Start, DeviceCommand.Ready2, DeviceCommand.Start })
        {
            long v = runner.Current.Version;
            bool stale = v == 3 && command is DeviceCommand.Ready1 or DeviceCommand.Start;
            var result = runner.Execute($"cmd-{v}-{command}", v, command);
            Check(result.Status == (stale ? Rejected : Completed));
        }
        Check(motor.Starts.SequenceEqual([2]) && runner.Current.State == new Station(Mode.Running, 2));
        Console.WriteLine("Device: late Ready1 and premature Start rejected, one start for ticket 2.");
    }
    sealed class SimulatedMotor : IReceiver<StartMotor>
    {
        public ReceiverContract Contract => default;
        public readonly List<int> Starts = [];
        public EffectOutcome Apply(RequestKey key, StartMotor command, CancellationToken token)
        {
            Starts.Add(command.Ticket);
            return EffectOutcome.Confirmed;
        }
    }
    sealed class Counted : IReceiver<PublishReport>
    {
        public ReceiverContract Contract { get; init; }
        public bool LoseFirst { get; init; }
        public int Calls;
        public EffectOutcome Apply(RequestKey key, PublishReport effect, CancellationToken token)
        {
            Calls++;
            return LoseFirst && Calls == 1 ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
        }
    }

    static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? condition = null)
    {
        if (!ok) throw new InvalidOperationException(condition);
    }
    static void Fails<T>(Action action) where T:Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Missing " + typeof(T).Name);
    }
}
