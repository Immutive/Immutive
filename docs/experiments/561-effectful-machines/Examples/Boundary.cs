using System.Text.Json;
using System.Text.Json.Serialization;
using Trial;

static class Boundary
{
    public static void Run()
    {
        int failures = 0;
        void Expect(string label, Func<bool> predicate)
        {
            try { if (predicate()) return; }
            catch (Exception e) { Console.WriteLine($"{label}: {e.GetType().Name}"); }
            Console.WriteLine("Failed: " + label);
            failures++;
        }

        Expect("Reject Ready(0)", () => !Samples.Device.Step(new(Mode.Ready, 0), DeviceCommand.Start).Accepted);
        Expect("Reject undeclared copy", () => !Samples.Reports.Step(new(Phase.Approved, (Copy)99), ReportCommand.Publish).Accepted);
        Expect("Local diagnostic", () => Intent<int>.Local.ToString().Contains("Local"));
        Expect("Safe default diagnostic", () => default(Intent<int>).ToString().Contains("Invalid"));
        Expect("No forged payload for local", () => RoundTrip(Intent<Ticket>.Local) == Intent<Ticket>.Local);
        Expect("Valid payload", () => RoundTrip(Intent<Ticket>.Send(new Ticket(1))).Value.Number == 1);
        Expect("Zero is a real payload", () => RoundTrip(Intent<int>.Send(0)).Value == 0);
        if (failures != 0) throw new InvalidOperationException($"{failures} boundary failures.");
        Console.WriteLine("Invalid state, diagnostics and payload round trips passed.");
    }

    static Intent<E> RoundTrip<E>(Intent<E> intent) where E:notnull =>
        JsonSerializer.Deserialize<Intent<E>>(JsonSerializer.Serialize(intent));

    readonly record struct Ticket
    {
        public int Number { get; }
        [JsonConstructor] public Ticket(int number) =>
            Number = number > 0 ? number : throw new ArgumentException("Not a valid ticket");
    }
}
