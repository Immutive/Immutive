# Immutive.Axes

[日本語](README.ja.md)

Find positions on a grid or in recorded data, even after a correction breaks the spacing rule.

## Correct a timestamp and search

Moving frame 4 (zero-based) from 1 to 1.125 seconds changes the first frame at or after 1.0625 seconds from 5 to 4. The event log counts both entries at the same timestamp.

```csharp
using Immutive.Axes;

var schedule = UniformAxis.Create(start: 0, step: 0.25, count: 9);
var corrected = schedule.WithValue(4, 1.125);
Console.WriteLine(schedule.LowerBound(1.0625));  // 5
Console.WriteLine(corrected.LowerBound(1.0625)); // 4

double[] times = [0, 0.75, 1.125, 1.125, 2];
var events = SampledAxis.Copy(times, allowDuplicates: true);
var match = events.Range(0.75, 1.125);
Console.WriteLine((match.Start, match.Count));    // (1, 3)
```

`WithValue` leaves the original intact and always returns a `SampledAxis`. The corrected axis has no `Step`. Use the returned axis for subsequent searches.

## Create coordinates

- `UniformAxis.Create` defines each point by `Math.FusedMultiplyAdd(step, i, start)`. Negative steps give descending order. Zero steps, negative counts, nonfinite values and ties after rounding are rejected. Rounding can change adjacent differences. Fitting a formula to recorded values can shift positions.
- `SampledAxis.Copy` copies the input and validates it in its original order. The default is strictly ascending. Specify `descending: true` for descending order and `allowDuplicates: true` to accept ties. Avoid concurrent writes during the copy.
- Both support empty axes. Coordinates and queries must be finite doubles. Signed zeros compare equal. A correction that violates the order or duplicate policy throws `ArgumentException`. Choose a value consistent with the order. The caller manages units and alignment with associated data.

## Read boundaries

On either kind of axis, `OrderedAxis.LowerBound` counts elements strictly before the key. These are smaller values in ascending order and larger values in descending order. Check for `Count` before indexing past the end. Pass the smaller endpoint first to `Range(low, high)` in either order. It returns the starting position and count in the original order, including both endpoints. An empty match has count zero.

## Try the source

Reference the development project from a .NET 10 or 11 project. With SDK 11 and both runtimes, run `python3 eng/ci.py` here to exercise the [example](sample/Program.cs) and [boundary checks](tests/Program.cs).

```sh
dotnet add reference path/to/products/Axes/src/Immutive.Axes/Immutive.Axes.csproj
```

## Costs and limitations

A generated axis uses constant storage. Construction scans all points if the formula alone cannot rule out ties after rounding. Searches check the estimated boundary against actual coordinates and fall back to binary search. Stored coordinates use binary search. `Slice(start, count)` retains the original formula and offset or the entire backing array. `ToArray()` and `WithValue` allocate an array proportional to the length, which can fail for a very large axis.

In a [single-host experiment](https://github.com/Immutive/Immutive/blob/9712c6e6dbc1eed5a916d216dce96f38e64cb4d7e5a9cdac71944ffc3c8e1c69/docs/experiments/semantic-collections/revisit/report.ja.md), construction and 64 searches on a generated grid took 320 ns / 0 B with dedicated code and 380 ns / 48 B with these types. For frequent corrections or dedicated implementations with similar guarantees, compare costs including copies.
