using System.Text.Json;
using System.Text.Json.Serialization;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Operations;
using Entry = Immutive.StateMachines.Recovery.JournalEntry<Operations.Device.Station, Operations.Device.Release, Operations.Device.Dispense>;
using static Immutive.StateMachines.Recovery.ExecutionStatus;

// A single process owns a fresh directory. The test controller kills it only
// between file replacements. These files are not a production store.
if (args.Length != 2 || !File.Exists("test-owner"))
    throw new ArgumentException("Run via restart.py");
string command = args[0];
int hour = int.Parse(args[1]);
void Pause(string point)
{
    if (point != command) return;
    File.WriteAllText("paused", point);
    Thread.Sleep(Timeout.Infinite);
}

var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
const string log = "host.jsonl";
var entries = File.Exists(log)
    ? File.ReadLines(log).Select(line => JsonSerializer.Deserialize<Entry>(line, options)).ToArray()
    : [];
void Append(Entry entry)
{
    string stage = entry.Status == Uncertain ? "intent" : "confirmation";
    Pause("before-" + stage);
    var text = (File.Exists(log) ? File.ReadAllText(log) : "") + JsonSerializer.Serialize(entry, options) + "\n";
    Files.Replace(log, text);
    Pause("after-" + stage);
}

int decisions = 0;
var machine = new Transition<Device.Station, Device.Release, Device.Dispense>(new(8),
    (state, input) => { decisions++; return Device.Decide(state, input); }, s => s.Stock >= 0);
var op = new Operation<Device.Station, Device.Release, Device.Dispense>(machine, "release/v1",
    new(TimeSpan.FromHours(48), TimeSpan.Zero, false), Guarantee.AtMostOnce);
var journal = new OperationJournal<Device.Station, Device.Release, Device.Dispense>("device", machine.Initial, Append, entries);
var receiver = new Receiver(hour, Pause);
var host = op.Bind(journal, receiver, new Clock(hour));
var input = new Device.Release(3, true);
Execution<Device.Station> result;
if (command == "recover")
{
    if (host.Current.PendingRequestId == "A" && host.Execute("B", 0, input).Status != Busy)
        throw new InvalidOperationException("A did not block B");
    result = await host.ResumeAsync("A");
    if (result.Status == NotFound && entries.Length == 0) result = host.Execute("A", 0, input);
}
else if (command == "history")
{
    if (host.Execute("B", 0, input).Status != Conflict || host.Execute("B", 1, input).Status != Completed)
        throw new InvalidOperationException("Version admission failed");
    result = host.Resume("A");
}
else if (command == "review")
{
    if (host.Execute("B", 0, input).Status != Busy)
        throw new InvalidOperationException("Review did not block B after restart");
    result = host.Resume("A");
}
else
{
    host.Execute("A", 0, input);
    throw new InvalidOperationException($"Missed cut {command}");
}
var current = host.Current;
Console.WriteLine($"{result.Status} {result.State.Stock} {current.Version} {current.State.Stock} " +
                  $"{current.PendingRequestId ?? "-"} {decisions} {receiver.Calls}");

sealed class Clock(int hour) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddHours(hour);
}

sealed class Receiver(int hour, Action<string> pause) : IReceiver<Device.Dispense>
{
    private sealed record Write(RequestKey Key, int Units, int Hour);
    public ReceiverContract Contract => new(ReplaySafety.Deduplicated, TimeSpan.FromHours(24));
    public int Calls { get; private set; }

    public EffectOutcome Apply(RequestKey key, Device.Dispense effect, CancellationToken token)
    {
        Calls++;
        pause("before-delivery");
        const string file = "device.json";
        var writes = File.Exists(file) ? JsonSerializer.Deserialize<List<Write>>(File.ReadAllText(file))! : [];
        if (!writes.Any(w => w.Key == key && hour - w.Hour < 24))
        {
            writes.Add(new(key, effect.Units, hour));
            Files.Replace(file, JsonSerializer.Serialize(writes));
        }
        pause("after-delivery");
        return EffectOutcome.Confirmed;
    }

    public async ValueTask<EffectOutcome> ApplyAsync(RequestKey key, Device.Dispense effect, CancellationToken token)
    {
        await Task.Yield();
        return Apply(key, effect, token);
    }
}

static class Files
{
    public static void Replace(string path, string contents)
    {
        using (var file = new FileStream(path + ".tmp", FileMode.CreateNew, FileAccess.Write))
        {
            file.Write(System.Text.Encoding.UTF8.GetBytes(contents));
            file.Flush(flushToDisk: true);
        }
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
