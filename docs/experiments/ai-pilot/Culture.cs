#:property PublishAot=false
// Post-hoc stress probe. Load only trusted submissions in their own dependency context.
using System.Globalization;
using System.Runtime.Loader;

foreach (var path in args)
{
    var file = Path.GetFullPath(path);
    var directory = Path.GetDirectoryName(file)!;
    var context = new AssemblyLoadContext(path);
    context.Resolving += (_, name) =>
    {
        string dependency = Path.Join(directory, name.Name + ".dll");
        return File.Exists(dependency) ? context.LoadFromAssemblyPath(dependency) : null;
    };
    var pilot = context.LoadFromAssemblyPath(file);
    Type factory = pilot.GetType("Factory", true)!;
    var apply = pilot.GetType("App", true)!.GetMethod("Apply")!;
    var before = Activator.CreateInstance(factory, 100, 110, "120", "bad")!;
    var expected = Activator.CreateInstance(factory, 120, 110, null, "bad")!;
    if (pilot.GetType("Allocation") is Type allocation)
    {
        // Two valid line quantities (60 and 41) can sum to 101.
        object?[] parameters = [40, 10, 101, null, null];
        if ((bool)allocation.GetMethod("TryCreate")!.Invoke(null, parameters)!)
            throw new InvalidOperationException("Over-allocation");
        var codes = ((System.Collections.IEnumerable)parameters[4]!).Cast<object>()
            .Select(v => v.GetType().GetProperty("Code")!.GetValue(v));
        Console.WriteLine($"{path} Allocation(40, 10, 101): {string.Join(", ", codes)}");
    }
    foreach (string scenario in new[] { "invariant", "positive", "negative" })
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        if (scenario == "positive") culture.NumberFormat.PositiveSign = "1";
        if (scenario == "negative") culture.NumberFormat.NegativeSign = "1";
        CultureInfo.CurrentCulture = culture;
        var writes = new List<object>();
        Func<object, bool> save = state => { writes.Add(state); return true; };
        var reply = apply.Invoke(null, [before, true, save])!;
        var status = reply.GetType().GetProperty("Status")!.GetValue(reply);
        var current = reply.GetType().GetProperty("Current")!.GetValue(reply);
        bool pass = status!.ToString() == "Saved" && Equals(expected, current) &&
            writes.Count == 1 && Equals(expected, writes.Single());
        Console.WriteLine($"{path} {scenario}: {(pass ? "PASS" : "FAIL")}, {status}, saves={writes.Count}, {current}");
    }
}
