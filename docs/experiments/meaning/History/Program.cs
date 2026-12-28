// Energy gained above capacity can be discarded only where explicitly permitted.
Step[] day = [new(+2, 0, 9, Spill: true), new(-5, 0, 9), new(+2, 0, 5), new(-1, 0, 9)];
var battery = History.Create(4, day);
var allowed = battery.AllowedAt(0);                        // +1 through +4
var rejected = battery.Change(0, 0, out var failure);      // first error at step 1
var repaired = battery.Change(0, allowed.Min, out _)!;     // leaves battery untouched
Console.WriteLine($"allowed={allowed}, rejected={failure}, final={battery.Final} -> {repaired.Final}");
Check(allowed == new Interval(1, 4) && failure == new Violation(1, -1) && rejected is null);
Check(battery.Final == 2 && repaired.Final == 1);
Check(battery.Change(0, +5, out var later) is null && later == new Violation(2, 6));

day[2] = day[2] with { Spill = true };
var flexible = History.Create(4, day);
Console.WriteLine($"with spill at step 2: {flexible.AllowedAt(0)}");
Check(flexible.AllowedAt(0) == new Interval(1, int.MaxValue) && battery.AllowedAt(0) == allowed);
Check(flexible.Change(0, int.MaxValue, out _)!.Final == 4);

// Same sum, same extrema of allowed levels. Spill makes the order observable.
Step gain = new(+7, 0, 10, Spill: true), use = new(-5, 0, 10);
Check(History.Create(6, [gain, use]).Final == 5 && History.Create(6, [use, gain]).Final == 8);
Check(History.Create(int.MinValue, [new(int.MaxValue, -1, 0)]).AllowedAt(0)
      == new Interval(int.MaxValue, int.MaxValue));
Check(History.Create(int.MaxValue, [new(int.MinValue, -1, -1)]).AllowedAt(0)
      == new Interval(int.MinValue, int.MinValue));

// A valid end level cannot compensate for an illegal prefix.
try
{
    History.Create(4, [new(-5, 0, 10), new(+5, 0, 10)], blockSize: 1);
    throw new InvalidOperationException("Invalid prefix accepted");
}
catch (ArgumentException) { }

var random = new Random(391);
int edits = 0;
for (int size = 1; size <= 32; size++)
{
    int opening = random.Next(-8, 9), level = opening;
    var events = new Step[size];
    for (int j = 0; j < size; j++)
    {
        int target = random.Next(-8, 9);
        bool spill = random.Next(2) == 1;
        int extra = spill && random.Next(2) == 1 ? random.Next(1, 6) : 0;
        events[j] = new(target - level + extra, target - random.Next(4),
            extra > 0 ? target : target + random.Next(4), spill);
        level = target;
    }

    foreach (int blockSize in new[] { 1, 5, 16, 64 })
    {
        var original = History.Create(opening, events, blockSize);
        for (int i = 0; i < size; i++)
        {
            var window = original.AllowedAt(i);
            Check(window == Flat.AllowedAt(opening, events, i));
            foreach (int amount in Enumerable.Range(-24, 49).Append(int.MinValue).Append(int.MaxValue))
            {
                var candidate = (Step[])events.Clone();
                candidate[i] = candidate[i] with { Amount = amount };
                var expected = Flat.Replay(opening, candidate, out int final);
                var changed = original.Change(i, amount, out var actual);
                Check((amount >= window.Min && amount <= window.Max) == (expected is null));
                Check(expected == actual && (expected is null ? changed?.Final == final : changed is null));
                Check(original.Final == level);
                if (changed != null)
                {
                    Check(ReferenceEquals(changed, original) == (events[i].Amount == amount));
                    Check(changed.AllowedAt(i) == window);
                    int other = (i + size / 2) % size;
                    Check(changed.AllowedAt(other) == Flat.AllowedAt(opening, candidate, other));
                }
                edits++;
            }
        }
    }
}
Console.WriteLine($"seed 391: {edits:N0} edits matched scalar replay");
Measure.Run();

static void Check(bool condition)
{
    if (!condition) throw new InvalidOperationException("History disagrees with replay");
}
