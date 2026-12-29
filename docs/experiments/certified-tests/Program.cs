using System.Text.Json;

internal static partial class Program
{
    static readonly string[] Names = ["Ticket", "Seats"];

    static Machine Reference(string name) => Purity.Bind(File.ReadAllText($"Reference/{name}.cs"));

    static void Export(string path)
    {
        CompilerTests.Run();
        Purity.CheckBoundary(File.ReadAllText("Reference/Ticket.cs"));
        var models = new Dictionary<string, Bounds>();
        foreach (var name in Names)
        {
            var b = Bounds.Derive(Reference(name));
            models.Add(name, b);
            Console.WriteLine($"{name} product={b.Product} reachable={b.Raw.Length} width={b.Width} " +
                $"layers={string.Join(',', b.Layers(2*b.Width-1))}");
        }
        using var file = File.Open(path, FileMode.CreateNew);
        JsonSerializer.Serialize(file, models);
    }

    public static void Main(string[] args)
    {
        if (args is ["export", var path]) Export(path);
        else if (args is ["evaluate", var output]) Evaluate(output);
        else if (args is ["measure"]) Measure();
        else if (args is ["check", var name, var input] && Names.Contains(name))
        {
            var verified = new Verified(name, Reference(name));
            string verdict = verified.Verify(File.ReadAllText(input));
            Console.WriteLine($"{name} {verdict}");
            Environment.ExitCode = verdict == "PASS" ? 0 : 1;
        }
        else if (args is [])
        {
            foreach (var example in Names)
            {
                var verified = new Verified(example, Reference(example));
                string result = verified.Verify(File.ReadAllText($"Reference/{example}.cs"));
                if (result != "PASS") throw new InvalidDataException(result);
                Console.WriteLine($"{example} {result}");
            }
        }
        else throw new ArgumentException("Use export NEW.json, check Ticket|Seats FILE.cs, evaluate NEW.json or measure");
    }
}
