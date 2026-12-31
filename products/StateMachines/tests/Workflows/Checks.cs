using System.Diagnostics;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;

namespace Workflows;

internal static class Checks
{
    private static void Require(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException(check);
    }

    private static void RejectFile(Action read)
    {
        try { read(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Accepted a damaged log or stale snapshot.");
    }

    public static async Task Main(string[] args)
    {
        bool worker = args is ["--interrupt", _, _];
        if (!worker && args.Length != 0) throw new ArgumentException("Run without arguments.");
        var folder = worker ? new DirectoryInfo(args[2]) : Directory.CreateTempSubdirectory();
        try
        {
            await Check("grid", Grid.Transition, new(20, 1, 5), new(10, 1, 4),
                invalid: new(20, 9, 0), constraint: new(20, 1, 8),
                expected: new Grid.Plan(14, new([
                    new Grid.Team(10, 10, new([new Grid.Job(1, 2), new Grid.Job(2, 3)])),
                    new Grid.Team(20, 10, new([new Grid.Job(1, 5), new Grid.Job(2, 2)]))
                ])),
                "team,job,units\n10,1,2\n10,2,3\n20,1,5\n20,2,2\n", Grid.Render);
            await Check("device", Device.Transition, new(12, 5, true), new(2, 3, true),
                invalid: new(12, 5, false), constraint: new(101, 5, true), expected: new Device.Axis(12, 100),
                "tick,position\n0,0\n1,5\n2,10\n3,12\n", Device.Simulate);
            await Check("import", Import.Transition, new("2\n3\n5"), new("8"),
                invalid: new("2\n-3"), constraint: new("50000001"), expected: new Import.Totals(3, 20, 100_000_000),
                "count,scaled_sum\n3,20\n", Import.Render);
            var source = new Report.Source(42, 1, 10);
            var newer = source with { Revision = 2 };
            await Check("report", Report.Transition, new(new(source, 10), new(source, 6)),
                new(new(newer, 3), new(newer, 10)),
                invalid: new(new(source, 11), new(source, 6)),
                constraint: new(new(source, 10), new(source with { PopulationId = 41 }, 6)), expected: 1,
                "population,revision,size,selected_and_verified\n42,1,10,6\n", Report.Render);
            if (worker) throw new InvalidOperationException("Did not interrupt a workflow.");

            var first = Grid.Transition.Initial;
            var edit = Grid.Transition.Step(first, new(20, 1, 5));
            Require(ReferenceEquals(first.Teams.Values[0], edit.State.Teams.Values[0]) &&
                first.Teams.Values[1].Jobs.Values[0].Units == 3 &&
                Grid.Transition.Step(first, new(20, 1, 7)).Accepted, "Path sharing and plan limit");
            var reduced = Grid.Transition.Step(first, new(10, 2, 0)).State;
            Require(!Grid.Transition.Step(reduced, new(20, 1, 9)).Accepted, "Team over limit, plan within limit");
            Require(!Report.Transition.Step(0, new(new(source, 4), new(source, 6))).Accepted,
                "Do not invent an intersection when the summary is ambiguous.");
            Require(!Import.Transition.Step(Import.Transition.Initial, new("1\0")).Accepted,
                "A trailing NUL is not a digit.");
            CheckCommands(folder.FullName);
            CheckPageRetry(folder.FullName);
            Console.WriteLine("Four workflow fault matrices and 1,000,000 readings passed.");
        }
        finally { if (!worker) folder.Delete(recursive: true); }

        async Task Check<S, I, E>(string name, Transition<S, I, E> machine, I input, I second, I invalid,
            I constraint, S expected, string csv, Func<E, string> render)
            where S : notnull where I : notnull where E : notnull
        {
            var operation = new Operation<S, I, E>(machine, name + "/v1");
            if (worker)
            {
                if (name != args[1]) return;
                using var log = OperationJournal<S, I, E>.OpenFile(Path.Combine(folder.FullName, "state.log"),
                    name, machine.Initial);
                var target = new Output<E>(folder.FullName, render);
                var interrupted = new Receiver<E>((key, effect) =>
                {
                    target.Apply(key, effect, default);
                    Console.WriteLine("output committed");
                    Console.Out.Flush();
                    Process.GetCurrentProcess().Kill();
                    throw new InvalidOperationException("Child survived Kill.");
                });
                operation.Bind(log, interrupted).Execute("0", 0, input);
                return;
            }

            var plan = machine.Step(machine.Initial, input);
            Require(plan.Accepted && Equals(plan.State, expected) && render(plan.Commands.Single()) == csv,
                name + " independent state and output");
            await CheckDispatch(operation, input, second, invalid, constraint, expected);
            CheckReplay(machine, input);
            await CheckRestart(folder.CreateSubdirectory(name).FullName, name, operation, input, expected, render, csv);
            CheckFencedOutput(folder.CreateSubdirectory(name + "-fenced").FullName, name, operation, input, render, csv);
            Console.WriteLine(name + " fault matrix passed");
        }
    }

    private static async Task CheckDispatch<S, I, E>(Operation<S, I, E> op,
        I input, I second, I invalid, I constraint, S expected)
        where S : notnull where I : notnull where E : notnull
    {
        var initial = op.Transition.Initial;
        using var first = new OperationJournal<S, I, E>("first", initial);
        using var other = new OperationJournal<S, I, E>("other", initial);
        var port = new Receiver<E>((_, _) => EffectOutcome.Confirmed);
        var app = op.Bind(first, port);
        foreach (var bad in new[] { invalid, constraint })
        {
            var rejection = app.Execute("0", 0, bad);
            Require(rejection.Status == Rejected && Equals(initial, rejection.State) &&
                app.Current == new ResourceSnapshot<S>(0, initial, null) && port.Calls == 0, "Reject before dispatch");
        }

        using var cancellation = new CancellationTokenSource();
        var pending = app.ExecuteAsync("0", 0, input, cancellation.Token);
        Require(!pending.IsCompleted && app.Execute("1", 0, second).Status == Busy, "Concurrent update");
        var independent = op.Bind(other, new Receiver<E>((_, _) => EffectOutcome.Confirmed));
        Require(independent.Execute("0", 0, input).Status == Completed, "Independent progress");
        cancellation.Cancel(); // The delayed confirmation still counts.
        port.Release.SetResult();
        Require((await pending).Status == Completed && app.Current == new ResourceSnapshot<S>(1, expected, null),
            "Late confirmation");
        Require(app.Execute("0", 0, input).Status == Completed && port.Calls == 1 &&
            app.Execute("0", 0, second).Status == Conflict && app.Execute("1", 0, second).Status == Conflict,
            "Retry identity and stale revision");
        Require(app.Execute("1", 1, second).Status == Completed, "Next request");
        var latest = app.Current;
        Require(Equals(app.Resume("0").State, expected) && latest.Version == 2 &&
            app.Current == latest && !Equals(latest.State, expected) && port.Calls == 2, "Old receipt");

        using var failed = new OperationJournal<S, I, E>("failed", initial);
        var down = new Receiver<E>((_, _) => throw new IOException("offline"));
        var recovery = op.Bind(failed, down);
        try { recovery.Execute("0", 0, input); throw new InvalidOperationException("Expected an outage."); }
        catch (IOException ex) when (ex.Message == "offline") { }
        Require(recovery.Resume("0").Status == NeedsReview && down.Calls == 1 &&
            recovery.Execute("1", 0, second).Status == Busy, "Manual review required");
        // Only this simulator knows the offline attempt did nothing and cannot arrive later.
        var evidence = new ResolutionEvidence(new("failed", "0"), 0, Resolution.NotAppliedAndFenced, "sim/offline");
        Require(recovery.Resolve(evidence with { Version = 1 }).Status == Conflict &&
            recovery.Resolve(evidence).Status == NotApplied && Equals(recovery.Current.State, initial),
            "Review the exact attempt");
    }

    private sealed class Clock : TimeProvider
    {
        internal TimeSpan Elapsed;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + Elapsed;
    }

    private static void CheckReplay<S, I, E>(Transition<S, I, E> machine, I input)
        where S : notnull where I : notnull where E : notnull
    {
        var op = new Operation<S, I, E>(machine, "replay", new(TimeSpan.FromSeconds(20),
            TimeSpan.FromSeconds(2), false), Guarantee.AtMostOnce);
        foreach (int seconds in new[] { 7, 8 })
        {
            using var journal = new OperationJournal<S, I, E>("resource", machine.Initial);
            var effects = new Dictionary<RequestKey, E>();
            var receiver = new Receiver<E>((key, effect) =>
            {
                if (effects.TryAdd(key, effect)) return EffectOutcome.Unknown;
                Require(Equals(effects[key], effect), "Retry changed effect");
                return EffectOutcome.Confirmed;
            }) { Contract = new(ReplaySafety.Deduplicated, TimeSpan.FromSeconds(10)) };
            var clock = new Clock();
            var app = op.Bind(journal, receiver, clock);
            Require(app.Execute("0", 0, input).Status == Uncertain, "Lost reply");
            clock.Elapsed = TimeSpan.FromSeconds(seconds);
            var status = app.Resume("0").Status;
            Require(effects.Count == 1 && (seconds == 7
                ? status == Completed && receiver.Calls == 2
                : status == NeedsReview && receiver.Calls == 1), "Strict retry deadline");
        }
    }

    private sealed class Receiver<E>(Func<RequestKey, E, EffectOutcome> send) : IReceiver<E> where E : notnull
    {
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Calls;
        public ReceiverContract Contract { get; init; } = new(ReplaySafety.None);
        public EffectOutcome Apply(RequestKey key, E effect, CancellationToken token)
        {
            Calls++;
            return send(key, effect);
        }

        public async ValueTask<EffectOutcome> ApplyAsync(RequestKey key, E effect, CancellationToken token)
        {
            var outcome = Apply(key, effect, token);
            await Release.Task;
            return outcome;
        }
    }

    private static async Task CheckRestart<S, I, E>(string folder, string name, Operation<S, I, E> operation,
        I input, S expected, Func<E, string> render, string csv) where S : notnull where I : notnull where E : notnull
    {
        var machine = operation.Transition;
        string path = Path.Combine(folder, "state.log");
        string output = Path.Combine(folder, "0.csv");
        using (OperationJournal<S, I, E>.CreateFile(path, name, machine.Initial)) { }
        var prefix = File.ReadAllBytes(path);

        var start = new ProcessStartInfo("dotnet")
        {
            ArgumentList = { typeof(Checks).Assembly.Location, "--interrupt", name, folder },
            UseShellExecute = false,
            RedirectStandardOutput = true
        };
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Cannot launch worker.");
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Require(child.ExitCode != 0 && (await child.StandardOutput.ReadToEndAsync()).Trim() == "output committed"
            && File.ReadAllText(output) == csv, "Interrupt after output, before local confirmation");

        var interrupted = File.ReadAllBytes(path);
        string partial = path + ".partial";
        File.WriteAllBytes(partial, interrupted.AsSpan(0, interrupted.Length - 1));
        RejectFile(() => OperationJournal<S, I, E>.OpenFile(partial, name, machine.Initial).Dispose());

        string stale = path + ".stale";
        File.WriteAllBytes(stale, prefix);
        using (var old = OperationJournal<S, I, E>.OpenFile(stale, name, machine.Initial))
            RejectFile(() => new Output<E>(folder, render).Inspect(old));

        using (var journal = OperationJournal<S, I, E>.OpenFile(path, name, machine.Initial))
        {
            Require(journal.Pending is { Status: Uncertain } && journal.Current.Version == 0, "Recover intent");
            var missing = Directory.CreateDirectory(Path.Combine(folder, "missing"));
            RejectFile(() => new Output<E>(missing.FullName, render).Inspect(journal));
            File.WriteAllText(Path.Combine(missing.FullName, "0.csv"), "wrong receipt");
            RejectFile(() => new Output<E>(missing.FullName, render).Inspect(journal));
        }
        Require(Program.Run(folder, false, 0, name, machine, [input], render) == 0, "Recover from original receipt");
        using var reopened = OperationJournal<S, I, E>.OpenFile(path, name, machine.Initial);
        Require(reopened.Current == new ResourceSnapshot<S>(1, expected, null) && reopened.Pending == null &&
            reopened.FindResolution("0") is { Outcome: Resolution.Applied } && File.ReadAllText(output) == csv,
            "Confirmation persisted without overwriting output");
    }

    private static void CheckFencedOutput<S, I, E>(string folder, string name, Operation<S, I, E> operation,
        I input, Func<E, string> render, string csv) where S : notnull where I : notnull where E : notnull
    {
        string path = Path.Combine(folder, "state.log");
        string stale = path + ".stale";
        var initial = operation.Transition.Initial;
        var output = new Output<E>(folder, render);
        using (var journal = OperationJournal<S, I, E>.CreateFile(path, name, initial))
        {
            var offline = new Receiver<E>((_, _) => EffectOutcome.Unknown);
            var app = operation.Bind(journal, offline);
            for (int version = 0; version < 2; version++)
            {
                string id = Output<E>.Id(version);
                Require(app.Execute(id, version, input).Status == Uncertain, "No evidence of publication");
                RejectFile(() => output.Inspect(journal));
                // This simulator has no queued work and never published the file.
                var proof = new ResolutionEvidence(new(name, id), version,
                    Resolution.NotAppliedAndFenced, "offline/attempt/" + id);
                Require(app.RequestReview(proof.Key, version).Status == NeedsReview, "Freeze before review");
                RejectFile(() => output.Inspect(journal));
                Require(app.Resolve(proof).Status == NotApplied &&
                    app.Current == new ResourceSnapshot<S>(version + 1, initial, null), "Fenced attempt");
                Require(output.Inspect(journal) == null, "Expected gap after verified non-publication");
            }
        }
        Require(Program.Run(folder, false, 2, name, operation.Transition, [input], render) == 0 &&
            File.ReadAllText(Path.Combine(folder, "2.csv")) == csv, "Next version after two fenced requests");
        using var current = OperationJournal<S, I, E>.OpenFile(path, name, initial);
        Require(output.Inspect(current) == null, "Keep both gaps after a later successful request");
        var missing = Directory.CreateDirectory(Path.Combine(folder, "missing"));
        RejectFile(() => new Output<E>(missing.FullName, render).Inspect(current));

        // An old version 0 has neither 0.csv nor 1.csv. The later 2.csv must still stop reopening.
        using var old = OperationJournal<S, I, E>.CreateFile(stale, name, initial);
        RejectFile(() => output.Inspect(old));
        File.WriteAllText(Path.Combine(folder, "0.csv"), csv);
        RejectFile(() => output.Inspect(current));
    }

    private static void CheckPageRetry(string root)
    {
        var folder = Path.Combine(root, "page-retry");
        var file = Path.Combine(root, "pages.txt");
        string[] rows = Enumerable.Repeat("1", 16_384).Append("-1").ToArray();
        string first = Path.Combine(folder, "0.csv");
        const string firstCsv = "count,scaled_sum\n16384,32768\n";

        void ExpectStop(string version, string status)
        {
            File.WriteAllLines(file, rows);
            var original = Console.Error;
            using var errors = new StringWriter();
            try
            {
                Console.SetError(errors);
                Require(Program.Main(["import", folder, version, file]) == 1 &&
                    errors.ToString().StartsWith(status, StringComparison.Ordinal), status);
            }
            finally { Console.SetError(original); }
            Require(Directory.GetFiles(folder, "*.csv").Length == 1 && File.ReadAllText(first) == firstCsv,
                "Retain only the accepted first page");
        }

        ExpectStop("new", "Rejected at 1.");
        rows[0] = "2";
        rows[^1] = "3";
        ExpectStop("0", "Conflict at 0.");
        rows[0] = "1";
        File.WriteAllLines(file, rows);
        for (int attempt = 0; attempt < 2; attempt++)
            Require(Program.Main(["import", folder, "0", file]) == 0 &&
                Directory.GetFiles(folder, "*.csv").Length == 2 && File.ReadAllText(first) == firstCsv &&
                File.ReadAllText(Path.Combine(folder, "1.csv")) == "count,scaled_sum\n16385,32774\n",
                "Correct the last reading and replay both pages without reapplying them");
        using var journal = OperationJournal<Import.Totals, Import.Page, Import.Totals>.OpenFile(
            Path.Combine(folder, "state.log"), "import", Import.Transition.Initial);
        Require(journal.Current == new ResourceSnapshot<Import.Totals>(2, new(16_385, 32_774, 100_000_000), null),
            "Two accepted pages after reopening");
    }

    private static void CheckCommands(string root)
    {
        string grid = Path.Combine(root, "edit");
        string motor = Path.Combine(root, "motor");
        string table = Path.Combine(root, "table");
        string batch = Path.Combine(root, "batch");
        Require(Program.Main(["grid", grid, "new", "20", "1", "5"]) == 0 &&
            Program.Main(["device", motor, "new", "12", "5", "closed"]) == 0 &&
            Program.Main(["report", table, "new", "42", "1", "10", "10", "6"]) == 0, "CLI");
        // Only an explicit new resource may create a journal, even if an output survives.
        var orphan = Directory.CreateDirectory(Path.Combine(root, "orphan")).FullName;
        File.Copy(Path.Combine(grid, "0.csv"), Path.Combine(orphan, "0.csv"));
        RejectFile(() => Program.Run(orphan, true, 0, "grid", Grid.Transition, [new Grid.Edit(20, 1, 5)], Grid.Render));
        try
        {
            Program.Run(orphan, false, 0, "grid", Grid.Transition, [new Grid.Edit(20, 1, 5)], Grid.Render);
            throw new InvalidOperationException("Recreated a missing journal.");
        }
        catch (FileNotFoundException) { }
        Require(!File.Exists(Path.Combine(orphan, "state.log")), "Missing journal must stay missing");
        RejectFile(() => Program.Run(grid, false, 1, "device", Device.Transition, [new Device.Move(10, 2, true)], Device.Simulate));
        RejectFile(() => Program.Run(grid, false, 2, "grid", Grid.Transition, [new Grid.Edit(20, 1, 5)], Grid.Render));
        Require(Program.Main(["grid", grid, "0", "20", "1", "5"]) == 0 &&
            Program.Main(["grid", grid, "1", "10", "1", "4"]) == 0 &&
            File.ReadAllText(Path.Combine(grid, "1.csv")) == "team,job,units\n10,1,4\n10,2,3\n20,1,5\n20,2,2\n",
            "Old request and next edit");

        var file = Path.Combine(root, "readings.txt");
        File.WriteAllLines(file, Enumerable.Repeat("3", 1_000_000));
        Require(Program.Main(["import", batch, "new", file]) == 0 &&
            Directory.GetFiles(batch, "*.csv").Length == 62 &&
            File.ReadAllText(Path.Combine(batch, "61.csv")) == "count,scaled_sum\n1000000,6000000\n",
            "Independent full aggregate");
    }
}
