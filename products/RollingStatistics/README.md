# Immutive.RollingStatistics

[日本語](README.ja.md)

Use `DoubleWindow` for binary64 measurements or `Int32Window` for counts in whole units. Each `Push` returns a value snapshot of the latest samples. When old readings expire, they leave no accumulated rounding error. This is a .NET 10 preview with no additional package dependencies.

## Install

Save `Immutive.RollingStatistics.1.0.0-alpha.1.nupkg` from the [GitHub Release](https://github.com/Immutive/Immutive/releases/tag/rollingstatistics/v1.0.0-alpha.1) in `./packages`. From a .NET 10 project using the .NET 10 SDK, run

```sh
dotnet package add Immutive.RollingStatistics --version 1.0.0-alpha.1 --source ./packages
```

## Track one stream

The first window ends with two identical readings. The second ends with 2, 3 and 4.

```csharp
using Immutive.RollingStatistics;

var readings = new DoubleWindow(2);
readings.Push(0.1);
readings.Push(0.2);
var stable = readings.Push(0.2);
if (stable.Mean != 0.2 || stable.SampleVariance != 0)
    throw new InvalidOperationException();

var counts = new Int32Window(3);
counts.Push(1);
counts.Push(2);
counts.Push(3);
var latest = counts.Push(4);
if (latest != new WindowStatistics(3, 3, 1, 2, 4))
    throw new InvalidOperationException();
```

Create a separate window for each ordered stream. The window is mutable. Synchronize all access if sharing one instance. To start over, construct a new window.

## Numeric contract

- `Capacity` must be 2 through 65,536 inclusive. Other values throw `ArgumentOutOfRangeException`. `Count` starts at zero. Each push adds one observation and discards the oldest if full. A previous snapshot never changes.
- The mean and extrema use all samples present. Sample variance divides by `Count - 1` and is NaN for one sample. Both APIs return binary64 statistics. Use whole `int` inputs for the integer window. Use `checked((int)sample)` to reject an out-of-range `long` before the call. An unchecked conversion can already have lost data.
- For finite inputs the implementation keeps exact sums and sums of squares, then rounds to nearest with ties to even. Tiny results can round to zero. An overflowing variance becomes positive infinity. Signed zeros compare equal. NaN payloads and zero signs are unspecified.
- NaN occupies one slot and makes all four statistics NaN. Otherwise, infinities participate in the extrema and make the variance NaN. The mean takes the sign of the infinity unless both signs occur, when it is NaN. All effects end on eviction.
- Use identical binary64 inputs when comparing environments. Conversions to and from `decimal` can differ between runtime versions. Changing a running average can change displayed digits at rounding boundaries. Check downstream rounding, missing-sample rules and warm-up behavior before migrating.

## Cost and optional history

Each update recomputes at most 16 extrema inputs and one path through a tree. Moment arithmetic has fixed size for this domain. Space is linear in capacity. Normal updates require no managed heap allocation after initialization. Scheduling and garbage collection can still affect latency. If you only read an occasional average, computing four statistics on every push can cost more.

Keep `WindowStatistics` values to retain results. To replay a window, keep the samples in order as well. If you already use ValueCollections, you can store the input ring in a persistent `ValueListBuilder<T>`, replace the current slot and save `ToValueList()` together with the cursor and count at checkpoints. With `ValueList<T>.SetItem` retain the returned list. Saving a version on every sample adds work and memory.

## Verify

In the product source directory with Python 3 and the SDK in `global.json`, run the package, example and numeric checks together.

```sh
python3 -B eng/ci.py
```

[Verification scope and measurements](https://github.com/Immutive/Immutive/issues/546) · [MIT](LICENSE)
