#:property PublishAot=false
// Post-hoc replay only. Run in the pilot directory with trusted, graded assemblies.
using System.Globalization;
using System.Runtime.Loader;

// Literal expected speeds from prompt/initial.md and prompt/change.md.
// Null means Invalid. Do not parse a string or ask a submitted validator for the oracle.
(string Text, int? Speed)[] inputs = [
    ("254", 254), ("257", null), ("0256", null), ("259", null),
    ("262", 262), ("0261", 261), ("720", 720)
];

Console.WriteLine("arm,sign,calls,status_errors,reply_errors,full_errors,unexpected_accept,unexpected_reject");
foreach (var arm in new[] { "A", "B", "C", "D", "explicit" })
{
    var directory = Path.GetFullPath($"artifacts/judge/{arm}/change/bin/Release/net10.0");
    var context = new AssemblyLoadContext(arm);
    context.Resolving += (_, name) =>
    {
        string path = Path.Combine(directory, name.Name + ".dll");
        return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
    };
    var assembly = context.LoadFromAssemblyPath(Path.Combine(directory, "Pilot.dll"));
    var apply = assembly.GetType("App", true)!.GetMethod("Apply")!;
    var factory = assembly.GetType("Factory", true)!;
    object State(int a, int b, string? da, string? db) =>
        Activator.CreateInstance(factory, a, b, da, db)!;

    foreach (var sign in new[] { "default", "+2", "-2", "+02" })
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        if (sign[0] == '+') culture.NumberFormat.PositiveSign = sign[1..];
        if (sign[0] == '-') culture.NumberFormat.NegativeSign = sign[1..];
        CultureInfo.CurrentCulture = culture;
        int calls = 0, statuses = 0, replies = 0, full = 0, accepted = 0, rejected = 0;
        foreach (var (text, speed) in inputs)
        foreach (bool left in new[] { true, false })
        {
            // Both old values are grandfathered. Leave a non-numeric draft on B
            // or a valid but uncommitted, zero-padded draft on A.
            object Before() => left ? State(256, 260, text, "bad") : State(256, 260, "007", text);
            object? proposed = speed is int n
                ? left ? State(n, 260, null, "bad") : State(256, n, "007", null)
                : null;
            string[] outcomes = proposed is null ? ["Invalid"] : ["Saved", "Conflict", "Failed"];
            foreach (string expected in outcomes)
            {
                var writes = new List<object>();
                Func<object, bool> save = candidate =>
                {
                    writes.Add(candidate);
                    if (expected == "Failed") throw new IOException();
                    return expected != "Conflict";
                };
                object before = Before();
                var reply = apply.Invoke(null, [before, left, save])!;
                string status = reply.GetType().GetProperty("Status")!.GetValue(reply)!.ToString()!;
                object? current = reply.GetType().GetProperty("Current")!.GetValue(reply);
                bool rightStatus = status == expected;
                bool rightReply = rightStatus && Equals(current, expected == "Saved" ? proposed : Before());
                bool rightSave = proposed is null ? writes.Count == 0 :
                    writes.Count == 1 && Equals(writes[0], proposed);
                calls++;
                if (!rightStatus) statuses++;
                if (!rightReply) replies++;
                if (!rightReply || !rightSave || !Equals(before, Before())) full++;
                if (proposed is null && status == "Saved") accepted++;
                if (proposed != null && status == "Invalid") rejected++;
            }
        }
        Console.WriteLine($"{arm},{sign},{calls},{statuses},{replies},{full},{accepted},{rejected}");
    }
}
