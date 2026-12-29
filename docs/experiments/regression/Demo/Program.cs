using System.Globalization;
using System.Reflection;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args is ["bench"] or ["bench", "reverse"])
{
    Measure.Run(args.Length == 2);
    return 0;
}
if (args is ["test", var value] && Enum.GetNames<Lane>().Contains(value))
{
    try
    {
        Regression.Run(Enum.Parse<Lane>(value));
        Console.WriteLine($"PASS {value}");
        return 0;
    }
    catch (RegressionFailure e)
    {
        Console.Error.WriteLine(e.Message);
        return e.Available ? 1 : 2;
    }
}
if (args.Length != 0) throw new ArgumentException("Use test LANE or bench.");

foreach (var lane in new[] { Lane.Sync, Lane.Inline, Lane.Delayed })
{
    Hand.Run(lane);
    Regression.Run(lane);
    Console.WriteLine($"repaired {lane} PASS");
}

var defects = new (Lane Lane, int Test, int Step, Input Action)[]
{
    (Lane.IgnoreCancel, 2, 4, Input.CancelAck),
    (Lane.IgnoreConflict, 1, 1, Input.RaceWrite),
    (Lane.ForgetTicket, 2, 3, Input.Lookup),
    (Lane.UseDraft, 2, 3, Input.Lookup),
    (Lane.DoubleRead, 1, 1, Input.RaceWrite)
};
foreach (var d in defects)
{
    var expected = (d.Test, d.Step, d.Action);
    Require(Failure(Hand.Run, d.Lane) == expected && Failure(Regression.Run, d.Lane) == expected,
        $"unexpected witness for {d.Lane}");
    // Switch back to the repaired implementation after each failed execution.
    Regression.Run(Lane.Delayed);
    Console.WriteLine($"detected {d.Lane} case={d.Test} step={d.Step} input={d.Action}");
}
Require(defects.Count(d => !Examples.Pass(d.Lane)) == 3, "original examples");

// Identical outputs in a bad reference and a bad candidate are still wrong.
foreach (var lane in new[] { Lane.SharedSync, Lane.SharedAsync })
{
    Require(Failure(Hand.Run, lane) == (2, 3, Input.Lookup) &&
        Failure(Regression.Run, lane) == (2, 3, Input.Lookup), "shared defect");
}
Regression.Run(Lane.RetryWhilePending);
Require(!Examples.Pass(Lane.RetryWhilePending), "original retry example should expose the held-out fault");
Console.WriteLine("shared defect rejected by independent expectations and frozen suite");
Console.WriteLine("held-out RetryWhilePending missed by generated suite, detected by original examples");
foreach (var lane in new[] { Lane.Sync, Lane.Inline, Lane.Delayed }) Extended.Run(lane);
foreach (var d in defects) Failure(Extended.Run, d.Lane);
Require(Failure(Extended.Run, Lane.RetryWhilePending) == (2, 2, Input.Save), "held-out after reselection");
Console.WriteLine("reselected suite detected all six defects");

var reference = new Session(Lane.Sync).Execute(Input.RaceWrite)!.Value;
var wrongOrder = reference with { Events = reference.Events.Replace("ReturnR RentW", "RentW ReturnR") };
try
{
    Assert.Step(new Session(Lane.Delayed), 1, 1, Input.RaceWrite, wrongOrder);
    throw new InvalidOperationException("reordering went undetected");
}
catch (RegressionFailure e) when (e.Available) { }
try
{
    Assert.Step(new Session(Lane.Sync), 1, 1, Input.CancelParked, reference);
    throw new InvalidOperationException("missing input treated as success");
}
catch (RegressionFailure e) when (!e.Available) { }

byte[] hand = Body(typeof(Hand)), generated = Body(typeof(Regression));
Console.WriteLine($"Run IL bytes={hand.Length}/{generated.Length} identical={hand.SequenceEqual(generated)}");
Require(hand.SequenceEqual(generated), "different release IL on the pinned compiler");
Console.WriteLine("PASS");
return 0;

static (int Test, int Step, Input Action) Failure(Action<Lane> run, Lane lane)
{
    try { run(lane); }
    catch (RegressionFailure e) when (e.Available) { return (e.Test, e.Step, e.Action); }
    throw new InvalidOperationException($"missed {lane}");
}

static byte[] Body(Type type) => type.GetMethod("Run", BindingFlags.Static | BindingFlags.Public)!
    .GetMethodBody()!.GetILAsByteArray()!;

static void Require(bool ok, string why)
{
    if (!ok) throw new InvalidOperationException(why);
}
