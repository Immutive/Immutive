using System.Text.Json;
using System.Text.Json.Serialization;
using Checkpoint = Supported.Journal<Supported.Device.Station, Supported.Device.Release, Supported.Device.Dispense>;

namespace Supported;

// A single writer per directory. The simulated device has its own durable state.
// A process exit here does not test the disk's behavior under physical power loss.
internal static class Disk
{
    private const string JournalFile = "journal.json";
    private const string DeviceFile = "device.json";
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly record struct Receipt(long Key, Device.Dispense Effect, int Writes);

    private static void Replace<T>(string path, T value, bool overwrite = true)
    {
        string pending = path + ".new";
        using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write))
        {
            JsonSerializer.Serialize(file, value, Json);
            file.Flush(flushToDisk: true);
        }
        File.Move(pending, path, overwrite);
    }

    private sealed class Port(Guarantee guarantee, string boundary)
        : IPort<Device.Station, Device.Release, Device.Dispense>
    {
        public void Cut(string point)
        {
            if (point == boundary) Environment.Exit(73);
        }

        public void Save(in Checkpoint journal)
        {
            Replace(JournalFile, journal, journal.Stage != Stage.Ready);
            Cut(journal.Stage.ToString());
        }

        public bool Apply(long key, in Device.Dispense effect)
        {
            int writes = 0;
            if (File.Exists(DeviceFile))
            {
                var prior = JsonSerializer.Deserialize<Receipt>(File.ReadAllBytes(DeviceFile), Json);
                if (prior.Key != key || prior.Effect != effect)
                    throw new InvalidDataException("Conflicting device request");
                if (guarantee == Guarantee.Keyed) return true;
                writes = prior.Writes;
            }
            // This file models the device operation and receipt as one atomic change.
            Replace(DeviceFile, new Receipt(key, effect, writes + 1));
            Cut("Applied");
            return true;
        }
    }

    public static void Run(string[] args)
    {
        if (args.Length != 2 || !File.Exists(".device-test"))
            throw new ArgumentException("Run disk_test.py in a private test directory");
        var guarantee = args[0] switch
        {
            "Keyed" => Guarantee.Keyed,
            "Unprotected" => Guarantee.None,
            _ => throw new ArgumentException("Unknown device guarantee")
        };
        var port = new Port(guarantee, args[1]);
        port.Cut("Before");
        var checkpoint = File.Exists(JournalFile)
            ? JsonSerializer.Deserialize<Checkpoint>(File.ReadAllBytes(JournalFile), Json)
            : default;
        var lane = new Lane<Device.Station, Device.Release, Device.Dispense>(checkpoint);
        var job = Fixtures.Device;
        // The caller resubmits the same key and input if it missed the return.
        var error = lane.Accept(ref port, 42, job.Initial, job.Input, job.Decide, guarantee);
        if (error != null) throw new InvalidDataException(error);
        Console.WriteLine(lane.Run(ref port));
    }
}
