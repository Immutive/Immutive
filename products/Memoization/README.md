# Immutive.Memoization

[日本語](README.ja.md)

Reuse a synchronous calculation on immutable inputs without mixing up functions, equality rules or cache lifetimes.

## Choose what matches

Revisiting the same document reuses its report. A new record gets its own report, even if the text is unchanged. Keep the memo for the duration of the editing session.

```csharp
using Immutive.Memoization;

var original = new Document("one\ntwo");
var reload = original with { Text = new string(original.Text.AsSpan()) };
var documents = Memoize.ByIdentity<Document, Report>(d => Analyze(d.Text));
var first = documents.Get(original);
Console.WriteLine(ReferenceEquals(first, documents.Get(original))); // True
Console.WriteLine(ReferenceEquals(first, documents.Get(reload)));   // False

var texts = Memoize.ByValue<string, Report>(Analyze, StringComparer.Ordinal, capacity: 32);
Console.WriteLine(ReferenceEquals(texts.Get(original.Text), texts.Get(reload.Text))); // True

static Report Analyze(string text)
{
    int lines = 0;
    foreach (var line in text.AsSpan().EnumerateLines()) lines++;
    return new Report(lines);
}

sealed record Document(string Text);
sealed record Report(int Lines);
```

The second memo can reuse a result across reloads because the report depends only on the exact text. Bind one calculation and immutable configuration per memo. `Get(key)` has no factory argument. Use a separate memo when the rule changes, or include all relevant settings in the key.

| Factory | Match | Retention |
|---|---|---|
| `ByIdentity` | Same non-null reference, ignoring overrides of equality | A weak table associates the result with the live key. Even a result pointing back to its key does not by itself keep that pair alive. No entry limit. |
| `ByValue` | Non-null key, including structs, with an explicit comparer | Strong references to at most `capacity` entries. The oldest insertion leaves first. Hits do not refresh it. The limit counts entries, not bytes or work in flight. |

The memo retains the delegate and its captures. A closure, a history or a caller retaining a result can keep keys alive. Release the memo when the scope ends. Garbage collection has no deadline. Null arguments throw `ArgumentNullException`, a non-positive capacity throws `ArgumentOutOfRangeException`. Successful null results and value types are supported.

## Try the development source

Reference [the project](src/Immutive.Memoization/Immutive.Memoization.csproj) directly. No package, generator or other Immutive product is required. From this directory with the pinned .NET 11 SDK, .NET 10 and 11 runtimes and Python 3, run both [consumers](samples/Program.cs) and [contract tests](tests/Contracts.cs).

```sh
python3 eng/ci.py
```

A price tree calls the same memo for each child. Updating two branches from the original version and returning to it produces totals of 140, 130, 150 and 140 cents. Only 4, 2, 2 and 0 nodes are computed respectively. This works without supplying a previous version because untouched nodes keep their identity. This requires a node’s total to be independent of its parent and position. Boxing a value anew for every lookup loses identity. The visit counter is single-threaded test instrumentation. Reloading the text above yields two lines.

## Safety and recovery

- The caller must supply deeply immutable inputs, a deterministic, thread-safe function safe to repeat, and results safe to share. Copying a record with `with` still shares nested mutable objects. Snapshot them first. A mutable array returned to a caller can corrupt all future hits. Return immutable values. Avoid clocks, changing culture and mutable captures. These properties are not checked automatically.
- Equal keys must agree on every observable outcome, including failures. For example, default double equality merges signed zeros. Key by the bits if the sign matters. A comparer must implement stable equality and consistent hashing, be thread-safe, non-blocking, non-throwing and never call back into the memo.
- Concurrent misses can run the function repeatedly outside the cache lock. While an entry stays resident, successful contenders use the published result. Eviction permits another publication. A throwing or cancelled call propagates its exception and publishes nothing. Another call can succeed independently. A later miss retries. Do not rely on exactly-once effects or return objects needing disposal.
- Re-entering an active key of the same memo on the same thread throws `InvalidOperationException`. Calls for other keys are allowed. Cross-thread cycles, stack depth and asynchronous completion are outside this guard. A returned `Task` is cached as an ordinary value, including later failure. Use synchronous results only.

## Evaluate the cost

Measure saved work against lookup, contention, allocation and live memory for your own history and hit rate. In the [#566 comparison](https://github.com/Immutive/Immutive/issues/566), caching a length alone lost even at 100% hits. For 16 scans of 64 characters on one thread, the identity crossover was between 25% and 50% on .NET 10 and between 10% and 25% on .NET 11. Those are observations on the research build, not defaults. Retaining more versions can keep large result graphs alive. Use direct calculation for cheap work or when reuse is unsafe.
