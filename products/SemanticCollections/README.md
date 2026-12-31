# Immutive.SemanticCollections

[日本語](README.ja.md)

Search a sorted sequence after a correction and count all ties at both ends of a range.

## Query times and scores with the same function

Moving frame 4 (zero-based) from 1 to 1.125 seconds changes the first frame at or after 1.0625 seconds from 5 to 4. Scores are in descending order and both people who scored 60 count.

```csharp
using Immutive.Collections;
using Immutive.SemanticCollections;

var frames = SteppedSequence.Create(start: 0, step: 0.25, count: 9);
var corrected = frames.WithValue(4, 1.125);
Console.WriteLine(frames.LowerBound(1.0625));    // 5
Console.WriteLine(corrected.LowerBound(1.0625)); // 4

var scores = StoredSequence.Copy([90, 72, 60, 60, 45],
    descending: true, allowDuplicates: true);
Console.WriteLine(CountInRange(scores, 60, 72));      // 3
Console.WriteLine(CountInRange(corrected, 1, 1.0625)); // 0

static int CountInRange<T>(ISortedSequence<T> source, T a, T b)
{
    if (source.OrderingComparer.Compare(a, b) > 0) (a, b) = (b, a);
    return source.UpperBound(b) - source.LowerBound(a);
}
```

In either direction, `LowerBound` counts elements before the key and `UpperBound` also counts ties. Both follow the sequence's comparer. A position of `Count` is past the end. The function orders the endpoints before subtracting the two bounds.

## Recover from an invalid edit

Continue the example by changing 72 to 95. The edit exceeds the first score of 90, so it fails and you can retry from the original sequence.

```csharp
try
{
    _ = scores.WithValue(1, 95);
}
catch (ArgumentException)
{
    var revised = scores.WithValue(1, 75);
    Console.WriteLine((scores[1], revised[1])); // (72, 75)
}
```

`WithValue` enforces order and the duplicate policy and always returns a `StoredSequence`. You cannot access `Step` after correcting a generated sequence. Use the returned sequence for subsequent searches.

## Choose a project reference

- [Immutive.Collections.Abstractions](src/Immutive.Collections.Abstractions/Immutive.Collections.Abstractions.csproj) defines the .NET Standard 2.0 contracts. The [query assembly](sample/Queries/Search.cs) references only this project. `ISortedSequence<T>` supports reading, ordering and boundary searches. `ISteppedSequence` also describes the generation rule for finite doubles.
- [Immutive.SemanticCollections](src/Immutive.SemanticCollections/Immutive.SemanticCollections.csproj) constructs and updates sequences on .NET 10 and 11. It references the contracts. For the examples above, reference this project and enable the standard implicit usings.
- Both are development projects for use from source. If you used Axes, update the project reference and namespace. Replace OrderedAxis, UniformAxis and SampledAxis with SortedSequence, SteppedSequence and StoredSequence respectively.

## Create a sequence

- `SteppedSequence.Create` generates each value with `Math.FusedMultiplyAdd(step, i, start)`. Negative steps give descending order. Zero steps, negative counts, nonfinite values and ties after rounding are rejected. Rounding can change adjacent differences. Regenerating a slice from its first value can shift subsequent values. Read them by index.
- `StoredSequence.Copy` copies the input and validates the requested order without sorting or approximation. The default is strictly ascending. Avoid concurrent writes during the copy.
- Both implementations support empty sequences. Elements and search keys must be finite doubles. Signed zeros compare equal. For `SortedSequence.Range(low, high)` **pass the smaller numeric endpoint first even in descending order**. It returns the starting position and count in the original order, including both endpoints. An empty match has count zero.

## Trust and limitations

Implementers must keep contents, enumeration order and comparisons stable and document the supported key domain. An external implementation can declare an interface without enforcing order or ownership. For untrusted doubles, copy and validate the data when the input is stable. Callers manage units and alignment with other data.

Elements that tie under the ordering comparer can have different values. For content equality and hashing, see the [ValueCollections contracts](../ValueCollections/README.md). Neither project depends on ValueCollections.

## Verification and costs

With SDK 11 and the .NET 10 and 11 runtimes, run `python3 eng/ci.py` here. It runs the [example](sample/Program.cs) and [checks against linear searches](tests/Program.cs) on both runtimes.

A generated sequence uses constant storage. Construction scans all points if the formula alone cannot rule out ties after rounding. Searches check the estimated boundary and fall back to binary search. Stored values use binary search. `Slice` retains the original formula and offset or the entire backing array. `ToArray()` and `WithValue` allocate an array proportional to the length, which can fail for very large sequences. Check costs separately for external implementations.

[Generation and correction study](https://github.com/Immutive/Immutive/issues/270) · [Contract separation study and limitations](https://github.com/Immutive/Immutive/issues/618)
