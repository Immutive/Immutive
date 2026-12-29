# How much must a receiver remember to execute a retried request once?

[日本語](README.ja.md) · [Research #385](https://github.com/Immutive/Immutive/issues/385)

To print exactly one label, give the search a C# operation and predicates for safety and completion. It derives **two states per job (one bit)** and their update rules. Surviving restart requires the print effect and record to commit together in this model. This spike tests that assumption without operating a device.

## Complete example

Run from this directory with the .NET 10 SDK. [Demo/Program.cs](Demo/Program.cs) references [Engine](Engine) with no external packages. The first send is delayed. After a query, a retry gets there first and its reply is lost. The client asks again after restart, then the original arrives. The JSON round trip simulates restoring the committed snapshot.

```sh
dotnet run -c Release --project Demo
```

```csharp
using System.Text.Json;
using RetryMemory;

static Receiver<int> Build(Goal<int> goal)
{
    var result = Synthesis.Find(goal, Boundary.Atomic, maxStates: 2);
    return result.Machine ?? throw new InvalidOperationException($"{result.Status} {result.Reason}");
}

var print = new Goal<int>(
    Initial: 0,
    Apply: count => count + 1,
    Safe: count => count <= 1,
    Complete: count => count == 1);

var receiver = Build(print);
Console.WriteLine($"Print states = {receiver.StateCount}");

var state = receiver.Initial;
void Deliver(Input input)
{
    var step = receiver.Handle(state, input);
    state = step.Next;
    Console.WriteLine($"{input} -> {step.Decision}, labels={state.Value}, memory={state.Memory}");
}

// The first send is delayed. The caller asks what to do.
Deliver(Input.Query);
Deliver(Input.Delivery); // The retry arrived. Its acknowledgement was lost.

// Simulate restoring the last atomic commit after a restart.
string saved = JsonSerializer.Serialize(state);
state = JsonSerializer.Deserialize<Snapshot<int>>(saved);
Deliver(Input.Query);
Deliver(Input.Delivery); // The original send finally arrived.

if (state.Value != 1) throw new InvalidOperationException("Expected one label.");

var replace = new Goal<int>(0, _ => 7, total => total <= 7, total => total == 7);
var once = replace with { CountExecutions = true };
Console.WriteLine($"Replace states = {Build(replace).StateCount}");
Console.WriteLine($"Replace once states = {Build(once).StateCount}");
```

```text
Print states = 2
Query -> Retry, labels=0, memory=0
Delivery -> Apply, labels=1, memory=1
Query -> Confirm, labels=1, memory=1
Delivery -> Skip, labels=1, memory=1
Replace states = 1
Replace once states = 2
```

Run `Find` at design time and reuse the receiver. `Handle` returns the decision and an immutable next snapshot. A host can use `Decide(memory, input)` for just the decision and next memory. The receiver can only observe delivery and query for the same logical request. It cannot see reply loss, delayed sends or the label count. One synthesized table has four entries.

| Memory | Delivery → next memory | Query → next memory |
|---|---|---|
| 0 | Apply → 1 | Retry → 0 |
| 1 | Skip → 1 | Confirm → 1 |

The interpretation of `0` and `1` as outstanding and executed emerges from the search. No execution bit or update formula is required as input. Another solution answers `Retry` in state 1 and acknowledges a subsequent `Skip`. Enumeration order picks the first table. The objective minimizes memory states. It gives no preference to lower latency or fewer messages.

## Minimum states by goal

[All four cases](Business/Goals.cs) start at zero. Printing increments by one, importing adds seven and replacing assigns seven. The value must stay at or below the target and equal it at completion. `CountExecutions` limits executions to at most one. The initial value fails completion here, so this requires exactly one.

| Goal | No restart | Atomic | Volatile | Split |
|---|---:|---:|---:|---:|
| Print | 2 | 2 | Impossible | Impossible |
| Import | 2 | 2 | Impossible | Impossible |
| Replace with the same value | 1 | 1 | 1 | 1 |
| Replace at most once | 2 | 2 | Impossible | Impossible |

`NoRestart` retains live memory. `Atomic` persists effect and receiver memory together. `Volatile` resets only receiver memory at restart. `Split` also allows a crash during execution to retain just the effect or just the memory. For replacement with only the final value constrained, always `Apply` on delivery and always answer `Retry` on query. One state means zero logical bits.

## Minimality and limits

The [witnesses](evidence/witnesses.txt) hinge on distinguishing two histories after a missing response.

1. The request never arrived. The suffix starting with a query must execute at least once.
2. The effect was committed and its reply was lost. The suffix must execute zero times.

An ordinary first delivery must `Apply` because `Skip` would acknowledge an unexecuted request. With one memory state, the next query looks identical in both histories. Couple their reliable continuations. Executing duplicates the second effect, finishing without execution loses the first, and waiting forever violates progress. This lower bound and the two-state table give the exact minimum.

For volatile memory, restart in both histories. For split persistence, let only the effect survive in the second. The query sees identical memory for any number of states. Conversely, memory alone looks just like a full commit with a lost reply. These pairs justify the impossibility entries independently of the two-state search limit.

Reusing attempt numbers within one job is harmless to this table. For **different jobs** with the same ID, payload and attempt number, compare an initial delay with an initial loss. The receiver sees the same query and successful retry. The next delivery could be the old delayed request to skip or the new job to execute. Distinguishing them requires more information. This two-job illustration is outside the single-job exhaustive check below.

## Search and verification

- Fix the client protocol from [#382](https://github.com/Immutive/Immutive/issues/382). Allow arbitrary finite prefixes with lost requests, queries and replies, restarts and one outstanding delayed request, which can arrive after success. A current delivery with `Apply` or `Skip` succeeds if acknowledged. `Confirm` finishes, `Retry` resends and `Wait` queries again. Recovery drains the delayed send first, then makes communication and commits reliable. Progress is conditional on recovery.
- [Search](Engine/Synthesis.cs) chooses both actions and successor states of deterministic receivers in increasing state count. There are `(6k²)^k` tables for k states. Any table agreeing on the rows used by a failing path or recovery cycle reproduces that witness. For the first print solution, 19 of 184 candidates required graph checks and 165 were excluded.
- [Proof](Engine/Proof.cs) checks safety in every reachable state, completion on success and absence of reliable cycles. The checker alone knows client phase, pending messages and execution count capped at two. The [independent Python checker](oracle.py) constructs a Cartesian product of tables and walks backwards from recovered terminal states. The checkers agreed on **all 9,312 verdicts** across 4 goals × 4 boundaries × (6 + 576), with 272 valid. C# also rechecked every exclusion individually. [Results by case](evidence/summary.txt)
- `Found` identifies a minimum in this model. `NoSolutionWithinBound` exhausts only the specified range. `Inconclusive` means a budget ran out. The implementation supports 1–3 states and defaults to 200,000 candidates including exclusions and 4,096 worlds per candidate. Independent coverage is for 1–2 states.
- Process inputs serially. Only restore a reachable committed snapshot for the same job and table. The host is responsible for provenance and persistence. The receiver checks the memory range. `T` must be immutable, equal values must have equivalent futures, and functions must be deterministic and total on reachable inputs. The `struct` constraint alone cannot enforce these assumptions. A real printer may lack a joint commit for paper output and local storage.

## Comparison with handwritten code

Each of 100,000 print jobs makes three decisions and memory updates for a retry delivery, a query after a lost reply and a late original. All implementations produced 100,000 apply decisions and 100,000 confirmations. Timings exclude persistence, key lookup, effect, transport and observation construction. #382 uses four prebuilt `NoAge` observations, preferring `Confirm` when allowed.

| Implementation | Per job | Additional allocation | One print search |
|---|---:|---:|---:|
| Handwritten bool | 5.65 ns | 0 B | None |
| #382 with supplied record | 80.72 ns | 0 B | 67.1 µs / 55,632 B |
| #385 with synthesized memory | 17.76 ns | 0 B | 86.6 µs / 87,120 B |

All three need one logical bit per print job. This `Snapshot` carries a `byte` even for one state. The shared print table has four 2 B entries. Array headers, padding, business values and IDs are separate. #382 infers sets of allowed actions under supplied observations. This search returns one deterministic table. They solve different search problems. Runtime allocation matched handwritten code and decisions took about 3.1 times as long.

.NET SDK 10.0.405, Linux x64, Release, tiered compilation disabled. Matched non-inlined wrappers, two warmups then median of 11 samples. Reported medians across five pairs of fresh processes with alternating order on a shared host. [Current timings and ranges](evidence/costs.csv) · [Baseline](Baseline/costs.csv)

## Reproduce

Use the .NET 10 SDK and Python 3.12. Add `--skip-purity` to the first command for a standalone copy without the repository's `products/`.

```sh
python3 -B verify.py --bundle RetryMemory.cs
dotnet run --file RetryMemory.cs
```

The default check uses Purity from [#383](https://github.com/Immutive/Immutive/pull/383) to check the [business functions with `with` expressions](Business/Goals.cs). It also requires `PURE001` on a constructor and a getter that read the clock. This gives no general purity proof for arbitrary delegates. For the comparison, supply the pinned [#382 sources](https://github.com/Immutive/Immutive/tree/2f4bf9b158464b0dbe61d424e264b919d9f34f0c5f11ac62d866463d76ca9e91/docs/experiments/receiver-rules).

```sh
python3 -B Baseline/compare.py /path/to/receiver-rules
```
