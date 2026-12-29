using System.Globalization;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length == 0)
{
    foreach (var lane in Enum.GetValues<Lane>())
    {
        Generated.Run(lane);
        Console.WriteLine($"PASS {lane} cases={Generated.Selected.Length} steps={Generated.Selected.Sum(t => t.Inputs.Length)}");
    }
    return;
}
var plans = Plans.Load();
switch (args)
{
    case ["verify"]:
        TinyAudit.Run();
        Evaluation.Boundary().Run(Lane.Sync);
        Evaluation.Boundary().Run(Lane.Delayed);
        foreach (var (name, tests) in plans)
        {
            foreach (var test in tests) test.Run(Lane.Delayed);
            Console.WriteLine($"PASS {name} cases={tests.Length} steps={tests.Sum(t => t.Inputs.Length)}");
        }
        break;
    case ["bench"]: Measure.Run(plans, 7); break;
    case ["evaluate"]: Evaluation.Check(plans); break;
    default: throw new ArgumentException("Use verify or bench. Evaluation requires the isolated experiment.");
}
