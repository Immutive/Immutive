# What must a receiver guarantee before a caller retries?

[日本語](README.ja.md) · [Research #372](https://github.com/Immutive/Immutive/issues/372) · [Inferred contracts](evidence/summary.txt) · [Counterexamples after removing one promise](evidence/counterexamples.txt)

Print exactly one label. A timeout looks the same whether the request vanished before printing or only the reply vanished afterwards. Giving up leaves zero labels in the first case. Trying a fresh request can print two in the second.

This spike takes an operation, a safety predicate and a completion predicate in C#. It returns **sets of receiver guarantees together with retry policies that work under them**. A human supplies the candidate guarantees and possible faults in a shared finite model. Nothing is sent to a device.

## What the application writes

In [the business rules](Business/Goals.cs), `Print` is an immutable value with a `Labels` count. Define the effect of one execution, the allowed states and the states where reporting completion is correct.

~~~csharp
public static Print Send(Print s) => new(s.Labels + 1);
public static bool Safe(Print s) => s.Labels <= 1;
public static bool Complete(Print s) => s.Labels == 1;
~~~

Use [the experimental types](Protocol.cs) with an initial count of zero. [Inference](Derive.cs) returns pairs of `Requires` and `Controller`. A C# predicate can also restrict the allowed actions.

~~~csharp
var job = new Goal<Retry.Print>("Print", new(0),
    Retry.Goals.Send, Retry.Goals.Safe, Retry.Goals.Complete);

var plans = Derive.Plans(job);
var withoutQueries = Derive.Plans(job, p => p.SendTimeout != Command.Query);
~~~

With all actions available there are two alternatives. Without queries only the first remains. Disallowing all further sends leaves no solution because the initial request may be lost. Minimal means dropping any single promise leaves no successful candidate policy. The alternatives can differ in size.

| Plan | Caller behavior | Receiver promises beyond the shared requirements |
|---|---|---|
| 31 | Retry with the same request ID | Recognize a completed ID and return success without executing it again |
| 111 | Query by ID, repeat queries on timeout and resend only after a negative reply | Never deny an existing completion and prevent earlier requests from executing after a negative reply |

**Shared requirements** prevent both an effect without a record and a record without an effect. Keep the record across restarts and throughout the retry and delayed delivery window. The effect and record must commit together at the chosen boundary. Enqueueing a print job and physically producing a label are different observations. A real device may lack the required guarantees.

## Reasoning from a counterexample

A truthful negative answer at query time still admits this history. The `late` case in the [handwritten table](Hand.csv) checks effects even after the caller has observed success.

| Event | Caller sees | Labels produced |
|---|---|---:|
| First send delayed | Timeout | 0 |
| Query | Missing | 0 |
| Retry arrives first | Success | 1 |
| Original finally arrives | No new reply | 2 |

Plan 111 uses `Fence` to exclude that history. A record written before the effect can instead report success with zero executions. A caller that only queries may wait forever for an undelivered request. This extends [#364](https://github.com/Immutive/Immutive/issues/364) with receiver effects and execution counts alongside commands and replies. The revision check used in [order persistence](../../../examples/BusinessDataManagement/Ledger.cs) lies outside the candidate policies.

## Changing the goal

| [Case](Cases.cs) | Required result | Minimal contracts |
|---|---|---|
| Print | Exactly one label | 31 or 111 |
| Import one event | Add 7 units and finish at 7 | 31 or 111 |
| Replace | Final value 7 | 0. Repeat the assignment under fresh IDs |
| Same replacement | Final value 7 and exactly one execution | 31 or 111 |

Zero means none of the seven extra promises. Recovery and the other model premises still apply. For same-ID retries where the receiver may skip an execution based on its record, even replacement requires protection against a record without an effect.

## How inference works

Each bit in the [shared model](Protocol.cs) excludes particular events. Absent a guarantee, the event is possible. Records are per request ID and an ID always refers to the same payload.

| Bit | Promise | Event excluded |
|---:|---|---|
| 1 | Logged | Effect alone survives |
| 2 | Sound | Completion recorded without the effect |
| 4 | Durable | Restart loses the record |
| 8 | Retained | Record expires while an old request can still execute |
| 16 | Dedup | Same ID executes again despite a completion record |
| 32 | Current | A stale negative reply despite an existing record |
| 64 | Fence | An earlier request executes after a negative reply |

1. Send once. Choose send S, query Q or hold H in each of three situations, in order of send timeout, query timeout and negative answer. This gives 27 same-ID policies plus Fresh, which resends with new IDs. An acknowledgement or a positive query ends the caller's work. The policy observes only its own actions and replies.
2. [Exploration](Derive.cs) collects promises that could block each failing path. Reaching the same state while requiring fewer absent promises already covers every suffix of the more restricted path. Compute [minimal hitting sets](Cuts.cs) that block every failure at least once for each policy. Keep the inclusion-minimal alternatives across policies.
3. Safety requires the business predicate at every reachable state and no false confirmation. Completion also requires successful termination after any finite period of disruption followed by recovery. Recovery drains an old message first, then precludes losses, added delays, split writes, restarts and expiry. Stale answers and re-execution remain possible without the relevant promises. Each reliable step must decrease a checked rank or repeat the state. A repeat permits indefinite waiting. Exploration stops at a safety violation, so a progress verdict alone cannot establish completion.
4. One logical request and at most one delayed send at a time. Lost responses and late replies to old requests are discarded. Execution counts distinguish 0, 1 and 2 or more. The business value follows the C# operation. Histories have no fixed length limit. Exceeding 4,096 expanded state and absence-mask pairs per policy or encountering an unsupported recovery edge stops inference. Concurrent requests, discovery of actual device behavior, optimality over arbitrary policies and numerical retention times are outside the scope.

## Verification and reproduction

The recorded run used .NET SDK 10.0.405 and Python 3.12. Run in this directory to print plans and then reproduce the checks and saved counterexamples.

~~~sh
dotnet run -c Release
DOTNET_TieredCompilation=0 python3 -B verify.py
~~~

- The [independent Python check](oracle.py) builds a separate graph for each of 4 goals × 28 policies × 128 contracts, including cycle detection after recovery. All 14,336 safety and progress verdict pairs and the inclusion-minimal sets agreed. Five of 128 contracts suffice for printing. Two of those are minimal.
- The [handwritten table](Hand.csv) replays 13 cases and 33 steps for both printing and importing. [Checks](Checks.cs) replay failing paths and exercise budget exhaustion. [Set tests](CutTests.cs) compare all 65,536 families over four bits, 512 seven-bit examples and edge cases with brute force.
- The [Purity check](Business/check_purity.py) compiles this checkout's 0.1.0-alpha.7 sources with the SDK's Roslyn. [The business rules passed](Business/purity.txt). PureByDefault flagged a clock-dependent constructor and getter with PURE001 each. It establishes neither device guarantees nor runtime purity.
- [Measurements](evidence/costs.csv) cover exploration and minimal contract derivation for all 28 policies per goal. Warm medians of 11 runs ranged from about 0.78 to 1.16 ms and 1.60 to 2.30 MB allocated on the current thread. Builds, independent verification and reporting are excluded. No runtime retry throughput was measured.

`verify.py --record` updates the local evidence after the checks. Use `--skip-purity` for a standalone copy without the product sources.
