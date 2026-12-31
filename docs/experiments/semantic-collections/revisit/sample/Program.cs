using Immutive.Axes;

// The schedule defines a frame every quarter second. A corrected timestamp no longer follows that rule.
var schedule = UniformAxis.Create(start: 0, step: 0.25, count: 9);
var corrected = schedule.WithValue(4, 1.125);
if (schedule.LowerBound(1.0625) != 5 || corrected.LowerBound(1.0625) != 4)
    throw new InvalidOperationException("The correction was lost.");
Console.WriteLine($"First frame at or after 1.0625 s, planned {schedule.LowerBound(1.0625)}, corrected {corrected.LowerBound(1.0625)}");

// Two events can have the same timestamp. Count both, including events right on the boundary.
double[] times = [0, 0.75, 1.125, 1.125, 2];
var events = SampledAxis.Copy(times, allowDuplicates: true);
times[1] = 0;
foreach (OrderedAxis axis in new OrderedAxis[] { schedule, corrected, events })
{
    var match = axis.Range(0.75, 1.125);
    if (match.Count != (axis == events ? 3 : 2)) throw new InvalidOperationException();
    Console.WriteLine($"Matching positions {match.Start} through {match.Start + match.Count - 1}");
}
